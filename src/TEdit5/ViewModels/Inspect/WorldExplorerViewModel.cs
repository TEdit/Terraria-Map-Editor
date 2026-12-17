using TEdit.Terraria.IO;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit.ViewModel;
using TEdit5.Services;

namespace TEdit5.ViewModels.Inspect;

/// <summary>Scans headers and recovery files, loading a full world only for an explicit preview.</summary>
public sealed partial class WorldExplorerViewModel : ReactiveObject
{
    private static readonly StringComparer Paths = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private readonly string _favoritesPath;
    private readonly WorldCache _cache;
    private readonly bool _selectedFolder;
    private readonly string? _steamWorlds;
    private readonly string[] _recent;
    private readonly Func<IEnumerable<(string UserId, string WorldsPath)>>? _discoverCloud;
    private readonly Func<CancellationToken, Task>? _beforeScanAsync;
    private readonly Func<string, (string DisplayPath, string? SourceLabel)?>? _displayPathResolver;
    private readonly Func<string?>? _displayFolderResolver;
    private Dictionary<BackupEntryViewModel, WorldCache.Entry> _cachedBackups = [];
    private Dictionary<BackupEntryViewModel, WorldCache.Snapshot> _sidecars = [];
    private int _previewRequest;
    private Dictionary<string, bool> _favorites = new(Paths);
    private WorldEntryViewModel[] _worlds = [];
    private bool _modded;
    private string _search = "";
    [Reactive] private bool _isLoading;
    [Reactive] private bool _hasCache;
    [Reactive] private bool _showPreviewPanel;
    [Reactive] private bool _isPreviewLoading;
    [Reactive] private string? _previewTitle;
    [Reactive] private World? _previewWorld;
    [Reactive] private double _previewWidth = 600;
    [Reactive] private string? _error;
    [Reactive] private WorldEntryViewModel? _selectedWorld;

    public string WorldFolder { get; }
    public string ModFolder { get; }

    public WorldExplorerViewModel(string? folder = null, string? favoritesPath = null)
        : this(folder, favoritesPath, new WorldCache(DocumentService.BackupDirectory, DocumentService.AutosaveDirectory)) { }

    internal WorldExplorerViewModel(string? folder, string? favoritesPath, WorldCache cache,
        EditorPreferences? preferences = null,
        Func<IEnumerable<(string UserId, string WorldsPath)>>? discoverCloud = null,
        Func<CancellationToken, Task>? beforeScanAsync = null,
        Func<string, (string DisplayPath, string? SourceLabel)?>? displayPathResolver = null,
        Func<string?>? displayFolderResolver = null)
    {
        _cache = cache;
        _selectedFolder = !string.IsNullOrWhiteSpace(folder);
        _beforeScanAsync = beforeScanAsync;
        _displayPathResolver = displayPathResolver;
        _displayFolderResolver = displayFolderResolver;
        _steamWorlds = preferences?.SteamWorldsPath;
        _recent = preferences?.RecentWorlds?.Take(20).ToArray() ?? [];
        _discoverCloud = discoverCloud;
        _favoritesPath = favoritesPath ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "TEdit5", "favorites.json");
        var worlds = new DirectoryInfo(string.IsNullOrWhiteSpace(folder) ? DefaultWorldFolder() : folder);
        if (worlds.Name.Equals("Worlds", StringComparison.OrdinalIgnoreCase)
            && worlds.Parent?.Name.Equals("tModLoader", StringComparison.OrdinalIgnoreCase) == true)
        {
            _modded = true;
            WorldFolder = Path.Combine(worlds.Parent.Parent!.FullName, "Worlds");
            ModFolder = worlds.FullName;
        }
        else
        {
            WorldFolder = worlds.FullName;
            var root = worlds.Name.Equals("Worlds", StringComparison.OrdinalIgnoreCase) ? worlds.Parent ?? worlds : worlds;
            ModFolder = Path.Combine(root.FullName, "tModLoader", "Worlds");
        }
    }

    public static string DefaultWorldFolder()
    {
        if (OperatingSystem.IsWindows())
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "Terraria", "Worlds");

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsMacOS())
            return Path.Combine(home, "Library", "Application Support", "Terraria", "Worlds");
        string? dataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        return Path.Combine(!string.IsNullOrWhiteSpace(dataHome) && Path.IsPathFullyQualified(dataHome)
            ? dataHome : Path.Combine(home, ".local", "share"), "Terraria", "Worlds");
    }

    public bool Modded
    {
        get => _modded;
        set
        {
            if (_modded == value) return;
            this.RaiseAndSetIfChanged(ref _modded, value);
            this.RaisePropertyChanged(nameof(CurrentFolder));
            this.RaisePropertyChanged(nameof(LocationText));
            this.RaisePropertyChanged(nameof(GameFolder));
            UpdateVisible();
        }
    }

    public string CurrentFolder => Modded ? ModFolder : WorldFolder;
    public string DisplayFolder => _displayFolderResolver?.Invoke() is { Length: > 0 } resolved ? resolved : CurrentFolder;
    /// <summary>In the browser, the folder is a path inside the page's own storage and means nothing to the user.</summary>
    public string LocationText => OperatingSystem.IsBrowser() ? TEdit.Properties.Language.browser_storage_location : DisplayFolder;

    /// <summary>The desktop system a page runs on: "windows", "mac" or "linux". Only the web version sets it.</summary>
    public static string? HostSystem { get; set; }

    /// <summary>Where the desktop game keeps the shown kind of world, for a page that cannot read that folder.</summary>
    public string? GameFolder => GameFolderFor(HostSystem, Modded);

    /// <summary>The same folders as <see cref="DefaultWorldFolder"/>, written so that a file dialog accepts them as typed.</summary>
    internal static string? GameFolderFor(string? system, bool modded)
    {
        string? game = system switch
        {
            "windows" => @"%USERPROFILE%\Documents\My Games\Terraria",
            "mac" => "~/Library/Application Support/Terraria",
            "linux" => "~/.local/share/Terraria",
            _ => null
        };
        if (game == null) return null;
        char slash = system == "windows" ? '\\' : '/';
        return game + (modded ? slash + "tModLoader" : "") + slash + "Worlds";
    }

    internal string? ResolveDisplayPath(string? path)
    {
        if (string.IsNullOrEmpty(path)) return path;
        return _displayPathResolver?.Invoke(path)?.DisplayPath ?? path;
    }
    public string Search
    {
        get => _search;
        set
        {
            this.RaiseAndSetIfChanged(ref _search, value ?? "");
            UpdateVisible();
        }
    }

    public WorldEntryViewModel[] Visible { get; private set; } = [];
    public bool IsEmpty => !IsLoading && Visible.Length == 0;

    internal async Task GeneratePreviewAsync(string path)
    {
        if (IsLoading) return;
        int request = ++_previewRequest;
        PreviewWorld = null;
        PreviewTitle = string.Format(Language.world_explorer_preview_format, Path.GetFileName(path));
        ShowPreviewPanel = true;
        IsPreviewLoading = true;
        try
        {
            if (!WorldCache.IsPlainFile(new FileInfo(path)) || new FileInfo(DocumentService.SidecarPath(path)).LinkTarget != null)
                throw new IOException(Language.world_explorer_modified_missing);
            var (world, error) = await World.LoadWorldAsync(path);
            if (request != _previewRequest) return;
            if (error != null || world?.Tiles is not { Length: > 0 } || world.TilesHigh <= 0 || world.TilesWide <= 0)
                throw error ?? new InvalidDataException();
            PreviewWidth = 200d * world.TilesWide / world.TilesHigh;
            PreviewWorld = world;
        }
        catch (Exception ex)
        {
            if (request == _previewRequest) PreviewTitle = $"{Language.common_error} · {ex.Message}";
        }
        finally
        {
            if (request == _previewRequest) IsPreviewLoading = false;
        }
    }

    internal void ClearPreview()
    {
        _previewRequest++;
        IsPreviewLoading = false;
        PreviewWorld = null;
        PreviewTitle = null;
        ShowPreviewPanel = false;
    }

    private void UpdateVisible()
    {
        string? previous = SelectedWorld?.FilePath;
        var term = Search.Trim();
        Visible = _worlds.Where(w => w.IsTModLoader == Modded && (term.Length == 0 ||
            w.Title.Contains(term, StringComparison.OrdinalIgnoreCase) ||
            w.CloudLabel.Contains(term, StringComparison.OrdinalIgnoreCase) ||
            w.FilePath.Contains(term, StringComparison.OrdinalIgnoreCase))).Order().ToArray();
        this.RaisePropertyChanged(nameof(Visible));
        this.RaisePropertyChanged(nameof(IsEmpty));
        SelectedWorld = Visible.FirstOrDefault(w => Paths.Equals(w.FilePath, previous));
        if (!IsLoading) ReportFilter();
    }

    public async Task RefreshAsync(CancellationToken token)
    {
        if (IsLoading) return;
        IsLoading = true;
        this.RaisePropertyChanged(nameof(IsEmpty));
        Error = null;
        try
        {
            await LoadAsync(token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            Error = e.Message;
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.TraceWarning(e.ToString());
            Error = e.Message;
        }
        finally
        {
            IsLoading = false;
            this.RaisePropertyChanged(nameof(IsEmpty));
        }
    }

    private async Task LoadAsync(CancellationToken token)
    {
        ClearPreview();
        if (_beforeScanAsync != null)
            await _beforeScanAsync(token);
        this.RaisePropertyChanged(nameof(DisplayFolder));
        this.RaisePropertyChanged(nameof(LocationText));
        var cached = new Dictionary<BackupEntryViewModel, WorldCache.Entry>();
        var sidecars = new Dictionary<BackupEntryViewModel, WorldCache.Snapshot>();
        var scan = new ScanSummary();
        try
        {
            var entries = await Task.Run(() => Scan(cached, sidecars, scan, token), token);
            token.ThrowIfCancellationRequested();
            _worlds = entries;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            ReportScan("status=cancelled");
            throw;
        }
        catch (Exception error)
        {
            ReportScan("failed", error);
            throw;
        }
        _cachedBackups = cached;
        _sidecars = sidecars;
        HasCache = cached.Count != 0;
        if (!_worlds.Any(w => w.IsTModLoader == Modded) && _worlds.Length != 0)
            Modded = !Modded;
        else UpdateVisible();
        ReportScan(scan.Describe(_selectedFolder, cached.Count, _worlds.Length) + " " + FilterSummary());
    }

    internal async Task<string?> ClearCacheAsync(Func<string, Task<bool>> confirm, CancellationToken token)
    {
        if (IsLoading) return null;
        IsLoading = true;
        Error = null;
        try
        {
            var entries = await Task.Run(() => _cache.Scan(token), token);
            token.ThrowIfCancellationRequested();
            if (entries.Length == 0)
            {
                await LoadAsync(token);
                return null;
            }
            if (!await confirm(WorldCache.Prompt(entries))) return null;
            var result = await Task.Run(() => _cache.DeleteConfirmed(entries, token), token);
            await LoadAsync(token);
            return result.Message;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            Error = e.Message;
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.TraceWarning(e.ToString());
            Error = e.Message;
        }
        finally
        {
            IsLoading = false;
            this.RaisePropertyChanged(nameof(IsEmpty));
        }
        return null;
    }

    private WorldEntryViewModel[] Scan(Dictionary<BackupEntryViewModel, WorldCache.Entry> cached,
        Dictionary<BackupEntryViewModel, WorldCache.Snapshot> sidecars, ScanSummary scan, CancellationToken token)
    {
        if (File.Exists(_favoritesPath))
        {
            try
            {
                var stored = JsonSerializer.Deserialize(File.ReadAllText(_favoritesPath), EditorJsonContext.Default.DictionaryStringBoolean);
                _favorites = new(stored ?? [], Paths);
            }
            catch (JsonException) { _favorites = new(Paths); }
        }

        var cacheEntries = _cache.Scan(token);
        var generated = cacheEntries.Select(e => e.World.Path).ToHashSet(Paths);
        var worlds = new List<WorldEntryViewModel>();
        foreach (var (directory, source) in new[] { (WorldFolder, scan.Vanilla), (ModFolder, scan.Mods) })
        {
            // Read-only discovery and previews can traverse a linked home (e.g. /home
            // -> /var/home). Keep the displayed path, skip file links and leave the
            // stricter ancestor checks in place for backup writes and cache deletion.
            token.ThrowIfCancellationRequested();
            var files = new Dictionary<string, List<BackupEntryViewModel>>(Paths);
            source.Enumerate(directory, path =>
            {
                token.ThrowIfCancellationRequested();
                if (generated.Contains(path) || WorldPath(path) is not { } key ||
                    !WorldCache.IsPlainFile(new FileInfo(path))) return;
                if (!files.TryGetValue(key, out var backups)) files[key] = backups = [];
                if (!Paths.Equals(path, key))
                {
                    var backup = new BackupEntryViewModel(path);
                    backups.Add(backup);
                    if (Sidecar(path) is { } sidecar) sidecars.Add(backup, sidecar);
                }
            });

            foreach (var (path, backups) in files)
            {
                token.ThrowIfCancellationRequested();
                var header = WorldCache.IsPlainFile(new FileInfo(path)) ? World.ReadWorldHeader(path) : null;
                if (header == null && backups.Count == 0) continue;
                var world = header != null ? new WorldEntryViewModel(header) : new WorldEntryViewModel(path);
                world.IsTModLoader |= Paths.Equals(directory, ModFolder) ||
                    WorldCache.IsPlainFile(new FileInfo(DocumentService.SidecarPath(path)));
                if (_favorites.TryGetValue(path, out bool favorite)) world.IsFavorite = favorite;
                if (_displayPathResolver?.Invoke(path) is { } resolved)
                {
                    world.CustomDisplayPath = resolved.DisplayPath;
                    world.CustomSourceLabel = resolved.SourceLabel ?? resolved.DisplayPath;
                }
                foreach (var backup in backups.OrderByDescending(b => b.Timestamp))
                    world.Backups.Add(backup);
                worlds.Add(world);
                source.Found++;
            }
        }

        AddExternalWorlds(worlds, generated, scan, token);

        // Cache names omit both the source directory and the original extension.
        // Keep vanilla and modded recovery files separate even when names collide.
        foreach (var entry in cacheEntries.OrderByDescending(e => e.World.Modified))
        {
            token.ThrowIfCancellationRequested();
            bool modded = entry.Sidecar != null;
            var candidates = worlds.Where(w => w.IsTModLoader == modded);
            var world = candidates.FirstOrDefault(w => Paths.Equals(Path.GetFileNameWithoutExtension(w.FileName), entry.Name))
                ?? candidates.FirstOrDefault(w => string.Equals(w.Title.Replace('_', ' '), entry.Name.Replace('_', ' '),
                    StringComparison.OrdinalIgnoreCase));
            if (world == null)
            {
                world = new WorldEntryViewModel(Path.Combine(modded ? ModFolder : WorldFolder, entry.Name + ".wld"))
                    { IsTModLoader = modded };
                worlds.Add(world);
            }
            var backup = new BackupEntryViewModel(entry.World.Path);
            cached.Add(backup, entry);
            if (entry.Sidecar != null) sidecars.Add(backup, entry.Sidecar);
            int index = 0;
            while (index < world.Backups.Count && world.Backups[index].Timestamp >= backup.Timestamp) index++;
            world.Backups.Insert(index, backup);
        }
        return worlds.ToArray();
    }

    private void AddExternalWorlds(List<WorldEntryViewModel> worlds, HashSet<string> generated, ScanSummary scan, CancellationToken token)
    {
        var seen = worlds.Select(w => w.FilePath).ToHashSet(Paths);
        var roots = new HashSet<string>(Paths) { WorldFolder, ModFolder };

        void Add(string file, bool cloud, string? account)
        {
            token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(file) || !Path.IsPathFullyQualified(file)) return;
            var path = Path.GetFullPath(file);
            if (!Paths.Equals(WorldPath(path), path) || generated.Contains(path) || !seen.Add(path)) return;
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                if (!cloud)
                {
                    scan.Recent.Missing = true;
                    worlds.Add(new WorldEntryViewModel(path));
                }
                return;
            }
            if (!WorldCache.IsPlainFile(info)) return;
            var header = World.ReadWorldHeader(path);
            if (header == null) return;
            var entry = new WorldEntryViewModel(header, isRecent: !cloud, isCloudSave: cloud, cloudUserId: account);
            entry.IsTModLoader |= WorldCache.IsPlainFile(new FileInfo(DocumentService.SidecarPath(path)));
            if (_favorites.TryGetValue(path, out bool favorite)) entry.IsFavorite = favorite;
            worlds.Add(entry);
            if (cloud) scan.Cloud.Found++;
            else scan.Recent.Found++;
        }

        void ScanCloud(string? folder, string? user)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder)) return;
            try
            {
                var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
                if (!roots.Add(root)) return;
                scan.Cloud.Enumerate(root, file =>
                {
                    try { Add(file, true, user); }
                    catch (Exception ex) when (Unavailable(ex)) { scan.Cloud.Inaccessible = true; }
                });
            }
            catch (Exception ex) when (Unavailable(ex)) { scan.Cloud.Inaccessible = true; }
        }

        ScanCloud(_steamWorlds, null);
        try
        {
            if (_discoverCloud != null)
                foreach (var (user, folder) in _discoverCloud()) ScanCloud(folder, user);
        }
        catch (Exception ex) when (Unavailable(ex)) { scan.Cloud.Inaccessible = true; }

        // Never enumerate the parent directory of a recent external file.
        scan.Recent.Attempted = _recent.Length != 0;
        foreach (var path in _recent)
            try { Add(path, false, null); }
            catch (Exception ex) when (Unavailable(ex)) { scan.Recent.Inaccessible = true; }
    }

    private static WorldCache.Snapshot? Sidecar(string path)
    {
        var file = new FileInfo(DocumentService.SidecarPath(path));
        return WorldCache.IsPlainFile(file) ? WorldCache.Snapshot.Read(file) : null;
    }

    // Local .bak / .TEdit generations belong to their original folder, unlike recovery caches.
    internal static string? WorldPath(string file)
    {
        if (file.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) return null;
        var path = DocumentService.CanonicalPath(file);
        return path.EndsWith(".wld", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(".world", StringComparison.OrdinalIgnoreCase) ? path : null;
    }

    internal async Task CreateBackupAsync(WorldEntryViewModel world)
    {
        if (IsLoading || !_worlds.Contains(world) || world.IsMissing || world.HasBackups) return;
        IsLoading = true;
        Error = null;
        try
        {
            var path = world.FilePath;
            if (!WorldCache.IsPlainDirectory(Path.GetDirectoryName(path)!) ||
                !WorldCache.IsPlainFile(new FileInfo(path)) || new FileInfo(DocumentService.SidecarPath(path)).LinkTarget != null)
                throw new IOException(Language.common_refresh);
            foreach (string suffix in new[] { ".bak", ".TEdit" })
            {
                var copy = path + suffix;
                await Task.Run(() => WorldFiles.Copy(path, copy));
                var entry = new BackupEntryViewModel(copy);
                if (Sidecar(copy) is { } sidecar) _sidecars.Add(entry, sidecar);
                world.Backups.Insert(0, entry);
            }
            SelectedWorld = world;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error = ex.Message;
        }
        finally { IsLoading = false; }
    }

    internal string BackupPrompt(BackupEntryViewModel backup)
    {
        var paths = _sidecars.TryGetValue(backup, out var sidecar)
            ? backup.FilePath + Environment.NewLine + sidecar.Path : backup.FilePath;
        return string.Format(Language.dialog_delete_backup_prompt, paths);
    }

    internal void DeleteConfirmedBackup(BackupEntryViewModel backup)
    {
        if (IsLoading || SelectedWorld is not { } world || !world.Backups.Contains(backup) ||
            Paths.Equals(backup.FilePath, world.FilePath)) return;
        try
        {
            if (_cachedBackups.TryGetValue(backup, out var entry))
            {
                if (_cache.DeleteConfirmed([entry], CancellationToken.None).Failed != 0)
                    throw new IOException(Language.common_refresh);
                _cachedBackups.Remove(backup);
                HasCache = _cachedBackups.Count != 0;
            }
            else
            {
                if (!Paths.Equals(WorldPath(backup.FilePath), world.FilePath)) return;
                var info = new FileInfo(backup.FilePath);
                var sidecar = _sidecars.GetValueOrDefault(backup);
                if (!WorldCache.IsPlainDirectory(info.DirectoryName!) || !WorldCache.IsPlainFile(info) ||
                    info.LastWriteTimeUtc != backup.Timestamp || info.Length != backup.FileSizeBytes ||
                    Sidecar(backup.FilePath) != sidecar)
                    throw new IOException(Language.common_refresh);
                File.Delete(backup.FilePath);
                if (sidecar != null) File.Delete(sidecar.Path);
            }
            _sidecars.Remove(backup);
            ClearPreview();
            world.Backups.Remove(backup);
            if (world.IsMissing && !world.HasBackups)
            {
                _worlds = _worlds.Where(entry => entry != world).ToArray();
                UpdateVisible();
            }
            Error = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error = ex.Message;
        }
    }

    public void ToggleFavorite(WorldEntryViewModel world)
    {
        if (IsLoading || world.IsMissing) return;
        try
        {
            var updated = new Dictionary<string, bool>(_favorites, Paths) { [world.FilePath] = !world.IsFavorite };
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_favoritesPath))!);
            var temp = _favoritesPath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(updated, EditorJsonContext.Default.DictionaryStringBoolean));
            File.Move(temp, _favoritesPath, true);
            _favorites = updated;
            world.IsFavorite = !world.IsFavorite;
            Error = null;
            UpdateVisible();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Error = e.Message;
        }
    }
}
