using System;
using System.Linq;
using Avalonia;
using TEdit.Terraria;
using TEdit.Terraria.Objects;
using TEdit.Terraria.TModLoader;

namespace TEdit5.Views;

// A virtual ID is meaningful only within the world which assigned it. Keep the
// archive name and internal (never localized) entry name through the async read.
internal readonly record struct ModPreviewKey(string ModName, string Category, string Name, PixelRect? Crop = null,
    bool AllowOriginFallback = false)
{
    private static bool IsMod(string mod, string name) =>
        !string.IsNullOrWhiteSpace(mod) && !string.IsNullOrWhiteSpace(name) &&
        !mod.Equals("Terraria", StringComparison.OrdinalIgnoreCase);

    public static ModPreviewKey? ForItem(Item item) =>
        IsMod(item.ModName, item.ModItemName) ? new(item.ModName, "Items", item.ModItemName) : null;

    public static ModPreviewKey? ForSheet(TileProperty tile) =>
        tile.Id >= WorldConfiguration.TileCount && IsMod(tile.ModName, tile.ShortName)
            ? new(tile.ModName, "Tiles", tile.ShortName) : null;

    public static ModPreviewKey? ForWall(WallProperty wall) =>
        wall.Id >= WorldConfiguration.WallCount && IsMod(wall.ModName, wall.ShortName)
            ? new(wall.ModName, "Walls", wall.ShortName, new PixelRect(44, 44, 16, 16), true) : null;

    public static ModPreviewKey? ForTile(TileProperty tile, int u = -1, int v = -1, SpriteItem? style = null,
        short[]? heights = null)
    {
        if (ForSheet(tile) is not { } sheet) return null;
        if (style == null && !tile.IsFramed && u < 0 && v < 0)
            return sheet with { Crop = new PixelRect(18, 18, 16, 16), AllowOriginFallback = true };

        var frame = style == null
            ? tile.Frames?.FirstOrDefault(f => u < 0 && v < 0 || f.UV.X == u && f.UV.Y == v)
            : tile.Frames?.ElementAtOrDefault(style.Style);
        if (frame?.SourceRect is [>= 0, >= 0, > 0, > 0] rect)
            return sheet with { Crop = new PixelRect(rect[0], rect[1], rect[2], rect[3]) };
        var size = style?.SizeTiles ?? frame?.Size ?? default;
        if (size.X <= 0 || size.Y <= 0)
            size = tile.FrameSize is { Length: > 0 } ? tile.FrameSize[0] : new(1, 1);
        var interval = style?.SizePixelsInterval ?? tile.TextureGrid + tile.FrameGap;
        int x = style?.UV.X ?? (u < 0 ? frame?.UV.X ?? 0 : u);
        int y = style?.UV.Y ?? (v < 0 ? frame?.UV.Y ?? 0 : v);
        int width = size.X * interval.X - tile.FrameGap.X;
        int height = heights?.Length == size.Y
            ? TmodTextureExtractor.ComputeFrameHeightFromCoordinateHeights(heights, tile.FrameGap.Y)
            : size.Y * interval.Y - tile.FrameGap.Y;
        if (x < 0 || y < 0 || width <= 0 || height <= 0) return null;
        return sheet with { Crop = new PixelRect(x, y, width, height) };
    }

    public static ModPreviewKey? ForMaterial(string kind, int id, int u, int v, TwldData? world)
    {
        if ((uint)id > ushort.MaxValue) return null;
        if (kind == "Wall" && id >= WorldConfiguration.WallCount)
        {
            if (world == null)
                return id < WorldConfiguration.WallProperties.Count ? ForWall(WorldConfiguration.WallProperties[id]) : null;

            if (!world.VirtualWallIdToMapIndex.TryGetValue((ushort)id, out int index) ||
                (uint)index >= world.WallMap.Count) return null;
            var wall = world.WallMap[index];
            return IsMod(wall.ModName, wall.Name)
                ? new(wall.ModName, "Walls", wall.Name, new PixelRect(44, 44, 16, 16), true) : null;
        }

        if (kind != "Tile" || id < WorldConfiguration.TileCount) return null;
        var tile = id < WorldConfiguration.TileProperties.Count ? WorldConfiguration.TileProperties[id] : null;
        if (world != null)
        {
            if (!world.VirtualTileIdToMapIndex.TryGetValue((ushort)id, out int index) ||
                (uint)index >= world.TileMap.Count) return null;
            var entry = world.TileMap[index];
            // The shared catalog may have been replaced while a picker was open.
            if (tile?.Name != entry.FullName)
                tile = new TileProperty { Id = id, Name = entry.FullName, IsFramed = entry.FrameImportant };
        }
        return tile == null ? null : ForTile(tile, u, v);
    }
}
