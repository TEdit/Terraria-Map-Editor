using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit.Terraria.Loaders;
using TEdit.Terraria.Objects;
using TEdit.Terraria.TModLoader;

namespace TEdit5.Services;

/// <summary>Resolve desktop overrides in the shared format without editing the global tile catalog.</summary>
internal sealed class SpriteOverrides(string? dataDirectory)
{
    private readonly ModTileConfigStore? _store = dataDirectory == null ? null : new(dataDirectory);

    internal static (string Mod, string Tile) Identity(TileProperty tile)
    {
        if (tile.Id < WorldConfiguration.TileCount) return ("Vanilla", tile.Name);
        // Mod identifiers come from the world, so never interpret them as a path.
        var mod = tile.ModName;
        if (string.IsNullOrWhiteSpace(mod) || string.IsNullOrWhiteSpace(tile.ShortName) ||
            mod.Equals("Vanilla", StringComparison.OrdinalIgnoreCase) ||
            mod.Any(c => !char.IsLetterOrDigit(c) && c != '_'))
            throw new InvalidDataException(Language.spriteeditor_grid_settings);
        return (mod, tile.ShortName);
    }

    internal ModTileOverride? Read(TileProperty tile, bool bundledOnly = false)
    {
        if (_store == null) return null;
        try
        {
            var (mod, name) = Identity(tile);
            if (bundledOnly)
                return _store.LoadBundled(mod)?.Tiles.TryGetValue(name, out var entry) == true ? entry : null;
            var result = _store.GetTileOverride(mod, name);
            if (result != null) Validate(result);
            return result;
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException or
            UnauthorizedAccessException or NotSupportedException or NullReferenceException)
        {
            // A malformed user file must not block opening the world or other sheets.
            Trace.TraceWarning(ex.Message);
            return null;
        }
    }

    internal static void Validate(ModTileOverride value)
    {
        if (value.TextureGrid.X < 1 || value.TextureGrid.Y < 1 || value.FrameGap.X < 0 || value.FrameGap.Y < 0 ||
            value.TextureGrid.X + value.FrameGap.X > short.MaxValue || value.TextureGrid.Y + value.FrameGap.Y > short.MaxValue ||
            value.FrameSize?.Any(s => s.X < 1 || s.Y < 1) == true ||
            value.Frames?.Any(f => f == null || f.Name == null || f.Size.X < 0 || f.Size.Y < 0) == true ||
            value.CoordinateHeights?.Any(h => h <= 0) == true)
            throw new InvalidDataException(Language.spriteeditor_grid_settings);
    }

    internal void Write(TileProperty tile, ModTileOverride? value)
    {
        if (value != null) Validate(value);
        var (mod, name) = Identity(tile);
        if (_store == null) return; // Embedded editor: session only.
        var path = _store.GetUserFilePath(mod);
        _store.ClearCache();
        var file = _store.LoadUser(mod);
        if (file.Tiles == null) throw new InvalidDataException(Language.spriteeditor_grid_settings);
        if (value == null)
        {
            if (!file.Tiles.Remove(name)) return;
        }
        else file.Tiles[name] = value;
        // Stage before replacing so an interrupted write cannot truncate other tiles' overrides.
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var staging = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                JsonSerializer.Serialize(stream, file, TerrariaJsonContext.Shared.ModTileOverrideFile);
            File.Move(staging, path, overwrite: true);
        }
        finally
        {
            _store.ClearCache();
            File.Delete(staging);
        }
    }

    internal static TileProperty Apply(TileProperty source, ModTileOverride? value)
    {
        if (value == null) return source;
        return new TileProperty
        {
            Id = source.Id, Name = source.Name, LocalizedName = source.LocalizedName, Key = source.Key,
            Color = source.Color, IsFramed = source.IsFramed, TextureWrap = source.TextureWrap,
            BiomeVariants = source.BiomeVariants, TreeMode = value.TreeMode, IsAnimated = value.IsAnimated,
            TextureGrid = value.TextureGrid, FrameGap = value.FrameGap,
            FrameSize = value.FrameSize is { Length: > 0 } ? value.FrameSize : source.FrameSize,
            Frames = value.Frames ?? source.Frames
        };
    }
}
