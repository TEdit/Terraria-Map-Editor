using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using TEdit.Configuration;
using TEdit.TexturePacks;
using TEdit.Terraria.TModLoader;

namespace TEdit5.Services;

// The desktop process starts one catalog before building its first window.
// Headless hosts and quick comparisons use the bundled sample without scanning Steam.
internal static class AppTextures
{
    private static TextureCatalog? _catalog;
    private static int _generation;
    private static int _vanilla, _mods;

    private static TextureCatalog Catalog
    {
        get
        {
            if (Volatile.Read(ref _catalog) is { } existing) return existing;
            var sample = CreateCatalog(null, TexturePaths.CacheDirectory, []);
            if (Interlocked.CompareExchange(ref _catalog, sample, null) is not { } winner) return sample;
            sample.Dispose();
            return winner;
        }
    }

    public static string? ContentDirectory { get; private set; }
    public static bool IsAvailable => Catalog.HasContent;
    public static int Generation => Volatile.Read(ref _generation);
    public static event Action? Changed;
    public static Task Ready { get; private set; } = Task.CompletedTask;
    public static Task ModsReady { get; private set; } = Task.CompletedTask;
    public static TextureSheet? Open(string key) => Catalog.Open(key);
    public static TextureSheet? OpenMod(string modName, string category, string name) =>
        Catalog.OpenMod(modName, category, name);

    public static TextureSheet? OpenMod(TwldData data, bool wall, ushort id)
    {
        if (wall)
        {
            if (!data.VirtualWallIdToMapIndex.TryGetValue(id, out int index) || (uint)index >= data.WallMap.Count)
                return null;
            var entry = data.WallMap[index];
            return OpenMod(entry.ModName, "Walls", entry.Name);
        }
        if (!data.VirtualTileIdToMapIndex.TryGetValue(id, out int tileIndex) || (uint)tileIndex >= data.TileMap.Count)
            return null;
        var tile = data.TileMap[tileIndex];
        return OpenMod(tile.ModName, "Tiles", tile.Name);
    }

    public static void Start() => Start(EditorPreferences.Load());

    public static void Start(EditorPreferences preferences)
    {
        Start(TexturePaths.ContentDirectory(preferences.TerrariaPath), TexturePaths.CacheDirectory,
            TexturePaths.ModRoots(preferences));
    }

    internal static void Start(string? content, string cache, IEnumerable<string> modRoots)
    {
        Dispatcher.UIThread.VerifyAccess();
        var catalog = CreateCatalog(content, cache, modRoots);
        var previous = Interlocked.Exchange(ref _catalog, catalog);
        previous?.Dispose();
        ContentDirectory = content;
        _vanilla = _mods = 0;
        Ready = ObserveAsync(catalog, catalog.Ready);
        ModsReady = ObserveAsync(catalog, catalog.ModsReady);
        if (previous != null) Refresh();
    }

    public static Task RefreshAsync()
    {
        var catalog = Catalog;
        return ObserveAsync(catalog, catalog.RefreshAsync());
    }

    public static Task RefreshModsAsync()
    {
        var catalog = Catalog;
        return ObserveAsync(catalog, catalog.RefreshModsAsync());
    }

    private static async Task ObserveAsync(TextureCatalog catalog, Task completion)
    {
        await completion.ConfigureAwait(false);
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (catalog != _catalog) return;
            int vanilla = catalog.Generation, mods = catalog.ModGeneration;
            if (_vanilla == vanilla && _mods == mods) return;
            _vanilla = vanilla;
            _mods = mods;
            Refresh();
        });
    }

    internal static void Refresh()
    {
        Dispatcher.UIThread.VerifyAccess();
        Interlocked.Increment(ref _generation);
        Changed?.Invoke();
    }

    public static void Shutdown()
    {
        Interlocked.Exchange(ref _catalog, null)?.Dispose();
        ContentDirectory = null;
    }

    internal static TextureCatalog CreateCatalog(string? content, string cache, IEnumerable<string> modRoots)
    {
        DesktopDiagnostics.Info("textures.start", string.IsNullOrWhiteSpace(content) ? "source=bundle" : "source=installed");
        // Detailed pack traces can include paths, mod names and exception text.
        // Keep them in the debugger only, separate from the local diagnostics log.
        return new TextureCatalog(content, cache, modRoots,
#if DEBUG
            log: message => Debug.WriteLine(message),
#endif
            observe: ReportLoad);
    }

    internal static void ReportLoad(TextureLoadSummary load, Exception? error)
    {
        if (error != null)
        {
            DesktopDiagnostics.Warn(load.Source switch
            {
                TextureSource.Bundle => "textures.bundle.failed",
                TextureSource.Vanilla => "textures.cache.failed",
                _ => "textures.mods.failed"
            }, error);
            return;
        }

        switch (load.Source)
        {
            case TextureSource.Bundle:
                DesktopDiagnostics.Info("textures.bundle.ready", $"sheets={load.Count}");
                break;
            case TextureSource.Vanilla:
                if (load.InvalidCache) DesktopDiagnostics.Warn("textures.cache.invalid");
                var storage = load.MemoryOnly ? "memory" : load.Count == 0 ? "empty" : "disk";
                DesktopDiagnostics.Info("textures.cache.ready",
                    $"sheets={load.Count} rebuilt={load.Rebuilt} skipped={load.Skipped} storage={storage}");
                break;
            case TextureSource.Mods:
                DesktopDiagnostics.Info("textures.mods.ready", $"archives={load.Count} skipped={load.Skipped}");
                break;
        }
    }
}
