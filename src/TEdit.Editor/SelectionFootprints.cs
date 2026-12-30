using System;
using TEdit.Geometry;
using TEdit.Terraria;

namespace TEdit.Editor;

// Resolve an entire footprint against the unchanged source before clearing any tile.
internal static class SelectionFootprints
{
    internal static SelectionRegion? Complete(World world, SelectionRegion? region)
    {
        if (region == null) return null;
        Func<int, int, bool> included = region.Contains;
        var clip = RectangleInt32.Intersect(region.Bounds, new(0, 0, world.TilesWide, world.TilesHigh));
        return SelectionRegion.FromPredicate(clip, (x, y) =>
            included(x, y) && Fits(world.Tiles, world.TileFrameImportant, x, y, included));
    }

    internal static bool Fits(Tile[,] tiles, bool[] frameImportant, int x, int y, Func<int, int, bool> included)
    {
        ref var tile = ref tiles[x, y];
        if (!tile.IsActive || tile.Type >= WorldConfiguration.TileCount) return true;
        var prop = WorldConfiguration.GetTileProperties(tile.Type);
        if (!prop.IsFramed) return true;
        var size = prop.GetFrameSize(tile.V);
        if (size.X <= 1 && size.Y <= 1) return true;
        var origin = World.GetAnchor(tile, x, y, frameImportant);
        for (int i = 0; i < size.X; i++)
        for (int j = 0; j < size.Y; j++)
            if (!included(origin.X + i, origin.Y + j)) return false;
        return true;
    }
}
