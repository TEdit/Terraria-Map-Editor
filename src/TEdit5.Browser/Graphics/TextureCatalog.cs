using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace TEdit.TexturePacks;

public enum TextureSource { Bundle, Vanilla, Mods }

public readonly record struct TextureLoadSummary(TextureSource Source, int Count = 0, int Rebuilt = 0,
    int Skipped = 0, bool MemoryOnly = false, bool InvalidCache = false);

/// <summary>
/// Browser counterpart of the desktop catalog. Vanilla.tpack is the only texture source: the readers for an
/// installed game, mod archives and the texture cache are not compiled into this project. The constructor
/// accepts their locations to match the desktop signature and ignores them.
/// </summary>
public sealed class TextureCatalog : IDisposable
{
    private readonly TexturePack? _pack;
    private readonly Action<string>? _log;
    private bool _disposed;

    public int Generation => 0;
    public int ModGeneration => 0;
    public Task Ready => Task.CompletedTask;
    public Task ModsReady => Task.CompletedTask;
    public bool HasContent => !_disposed && _pack != null;

    public TextureCatalog(string? contentDirectory, string cacheDirectory, IEnumerable<string>? modRoots = null,
        Action<string>? log = null, Action<TextureLoadSummary, Exception?>? observe = null)
    {
        _log = log;
        try
        {
            _pack = new TexturePack(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Content", TexturePack.FileName)));
            observe?.Invoke(new(TextureSource.Bundle, _pack.Count), null);
        }
        catch (Exception error) { observe?.Invoke(new(TextureSource.Bundle), error); }
    }

    public Task RefreshAsync() => Task.CompletedTask;
    public Task RefreshModsAsync() => Task.CompletedTask;
    public TextureSheet? OpenMod(string modName, string category, string name) => null;

    /// <summary>Accepts keys with or without Images/ and the .xnb extension.</summary>
    public TextureSheet? Open(string key)
    {
        if (_disposed || _pack == null || string.IsNullOrWhiteSpace(key)) return null;
        key = key.Replace('\\', '/');
        if (key.EndsWith(".xnb", StringComparison.OrdinalIgnoreCase)) key = key[..^4];
        if (!key.StartsWith("Images/", StringComparison.OrdinalIgnoreCase)) key = "Images/" + key;
        try { return _pack.Open(key); }
        catch (Exception error)
        {
            _log?.Invoke($"Cannot read {key}: {error.Message}");
            return null;
        }
    }

    public void Dispose() => _disposed = true;
}
