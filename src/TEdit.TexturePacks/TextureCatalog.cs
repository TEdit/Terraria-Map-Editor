namespace TEdit.TexturePacks;

public enum TextureSource { Bundle, Vanilla, Mods }

/// <summary>One result per load, without archive names, asset keys or filesystem locations.</summary>
public readonly record struct TextureLoadSummary(TextureSource Source, int Count = 0, int Rebuilt = 0,
    int Skipped = 0, bool MemoryOnly = false, bool InvalidCache = false);

/// <summary>Thread-safe CPU lookup shared by the editor's renderer and preview services.</summary>
public sealed class TextureCatalog : IDisposable
{
    private readonly string? _content;
    private readonly string _cache;
    private readonly Action<string>? _log;
    private readonly Action<TextureLoadSummary, Exception?>? _observe;
    private readonly CancellationTokenSource _shutdown = new();
    private readonly string[] _modRoots;
    private readonly SemaphoreSlim _modRefresh = new(1);
    private readonly SemaphoreSlim _refresh = new(1);
    private readonly Lazy<TexturePack?> _sample;
    private volatile NativeTexturePack? _native;
    private volatile IReadOnlyDictionary<string, ModTexturePack> _mods =
        new Dictionary<string, ModTexturePack>();
    private int _generation;
    private int _modGeneration;
    private volatile int _disposed;

    public int Generation => Volatile.Read(ref _generation);
    public int ModGeneration => Volatile.Read(ref _modGeneration);
    public Task Ready { get; }
    public Task ModsReady { get; }
    public bool HasContent => _disposed == 0 && (_content != null || _sample.Value != null);

    public TextureCatalog(string? contentDirectory, string cacheDirectory,
        IEnumerable<string>? modRoots = null, Action<string>? log = null,
        Action<TextureLoadSummary, Exception?>? observe = null)
        : this(contentDirectory, cacheDirectory, modRoots, log, Path.Combine(AppContext.BaseDirectory, "Content"), observe)
    {
    }

    internal TextureCatalog(string? contentDirectory, string cacheDirectory, IEnumerable<string>? modRoots,
        Action<string>? log, string bundleDirectory, Action<TextureLoadSummary, Exception?>? observe = null)
    {
        _cache = cacheDirectory;
        _log = log;
        _observe = observe;
        string file = TexturePack.FileName;
        bool forced = false;
#if DEBUG
        string? mode = Environment.GetEnvironmentVariable("TEDIT_TEXTURE_SAMPLE");
        forced = mode is "full" or "half" or "quarter";
        if (mode is "full" or "quarter") file = $"Vanilla.{mode}.tpack";
#endif
        _content = forced || string.IsNullOrWhiteSpace(contentDirectory) ? null : contentDirectory;
        _sample = new Lazy<TexturePack?>(() =>
        {
            try
            {
                var pack = new TexturePack(File.ReadAllBytes(Path.Combine(bundleDirectory, file)));
                Report(new(TextureSource.Bundle, pack.Count));
                return pack;
            }
            catch (Exception ex)
            {
                Report(new(TextureSource.Bundle), ex);
                _log?.Invoke($"Cannot load {file}: {ex.Message}");
                return null;
            }
        });
        Ready = RefreshAsync();
        _modRoots = modRoots?.ToArray() ?? [];
        ModsReady = RefreshModsAsync();
        if (_modRoots.Length == 0) Report(new(TextureSource.Mods));
    }

    private void Report(TextureLoadSummary summary, Exception? error = null)
    {
        try { _observe?.Invoke(summary, error); }
        catch (Exception) { /* An observer cannot invalidate a successful load. */ }
    }

    /// <summary>Re-scan installed mod archives independently from vanilla sheets.</summary>
    public Task RefreshModsAsync()
    {
        if (_modRoots.Length == 0 || _disposed != 0) return Task.CompletedTask;
        return Task.Run(async () =>
        {
            await _modRefresh.WaitAsync().ConfigureAwait(false);
            try
            {
                var token = _shutdown.Token;
                token.ThrowIfCancellationRequested();
                var mods = ModTexturePack.Build(_modRoots, _cache, _log, token, out int skipped);
                token.ThrowIfCancellationRequested();
                _mods = mods;
                Interlocked.Increment(ref _modGeneration);
                Report(new(TextureSource.Mods, mods.Count, Skipped: skipped));
            }
            catch (OperationCanceledException) when (_shutdown.IsCancellationRequested) { }
            catch (Exception ex)
            {
                Report(new(TextureSource.Mods), ex);
                _log?.Invoke($"Mod texture cache unavailable: {ex.Message}");
            }
            finally { _modRefresh.Release(); }
        });
    }

    /// <summary>Revalidate XNBs, keeping the previous snapshot available until publication.</summary>
    public Task RefreshAsync()
    {
        if (_content == null || _disposed != 0) return Task.CompletedTask;
        return Task.Run(async () =>
        {
            await _refresh.WaitAsync().ConfigureAwait(false);
            try
            {
                var token = _shutdown.Token;
                token.ThrowIfCancellationRequested();
                var next = NativeTexturePack.Refresh(_content, Path.Combine(_cache, "Vanilla.tcache"), _log, token, out var summary);
                token.ThrowIfCancellationRequested();
                _native = next;
                Interlocked.Increment(ref _generation);
                Report(summary);
            }
            catch (OperationCanceledException) when (_shutdown.IsCancellationRequested) { }
            catch (Exception ex)
            {
                Report(new(TextureSource.Vanilla), ex);
                _log?.Invoke($"Full texture cache unavailable: {ex.Message}");
                _native = null;
                Interlocked.Increment(ref _generation);
            }
            finally { _refresh.Release(); }
        });
    }

    /// <summary>Accepts keys with or without Images/ and the .xnb extension.</summary>
    public TextureSheet? Open(string key)
    {
        if (_disposed != 0 || string.IsNullOrWhiteSpace(key)) return null;
        key = key.Replace('\\', '/');
        if (key.EndsWith(".xnb", StringComparison.OrdinalIgnoreCase)) key = key[..^4];
        if (!key.StartsWith("Images/", StringComparison.OrdinalIgnoreCase)) key = "Images/" + key;
        if (key.Contains("..", StringComparison.Ordinal) || key.Contains(':') || key.Contains("//")) return null;

        var native = _native;
        bool sampleFirst = native == null && Generation == 0;
        if (sampleFirst && OpenSample(key) is { } preview) return preview;
        if (native != null)
        {
            try
            {
                if (native.Open(key, _content!, _log) is { } sheet) return sheet;
            }
            catch (Exception ex) { _log?.Invoke($"Cannot load {key}: {ex.Message}"); }
        }
        else if (_content != null)
        {
            // Cover both a missing startup sample and a failed cache build.
            try
            {
                string path = Path.Combine(_content, key + ".xnb");
                if (!File.Exists(path)) return sampleFirst ? null : OpenSample(key);
                using var input = File.OpenRead(path);
                return XnbTextureReader.Read(key, input);
            }
            catch (Exception ex) { _log?.Invoke($"Cannot load {key}: {ex.Message}"); }
        }

        return sampleFirst ? null : OpenSample(key);
    }

    private TextureSheet? OpenSample(string key)
    {
        try { return _sample.Value?.Open(key); }
        catch (Exception ex)
        {
            _log?.Invoke($"Cannot read fallback {key}: {ex.Message}");
            return null;
        }
    }

    public TextureSheet? OpenMod(string modName, string category, string name)
    {
        if (_disposed != 0 || string.IsNullOrEmpty(modName) || string.IsNullOrEmpty(category) ||
            string.IsNullOrEmpty(name) || !_mods.TryGetValue(modName, out var mod)) return null;
        try { return mod.Open(category, name); }
        catch (Exception ex)
        {
            _log?.Invoke($"Cannot read {modName}/{category}/{name}: {ex.Message}");
            return null;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0) _shutdown.Cancel();
    }
}
