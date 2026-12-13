using System;
using System.Collections.Generic;
using TEdit.Geometry;
using TEdit.Terraria;

namespace TEdit.Editor;

public partial class WorldEditor
{
    public static (HashSet<Vector2Int32> Highlight, int Color) TraceWire(World world, TilePicker picker, Vector2Int32 location)
    {
        if (world == null) return (null, 0);

        if (!world.ValidTileLocation(location)) return (null, 0);

        var tile = world.Tiles[location.X, location.Y];
        if (!tile.HasWire) return (null, 0);

        // Determine which wire color to trace
        int color = 0;

        // Prefer active TilePicker color if it exists on this tile
        if (picker.RedWireActive && tile.WireRed) color = 1;
        else if (picker.BlueWireActive && tile.WireBlue) color = 2;
        else if (picker.GreenWireActive && tile.WireGreen) color = 3;
        else if (picker.YellowWireActive && tile.WireYellow) color = 4;
        // Fallback: first wire found on tile
        else if (tile.WireRed) color = 1;
        else if (tile.WireBlue) color = 2;
        else if (tile.WireGreen) color = 3;
        else if (tile.WireYellow) color = 4;

        if (color == 0) return (null, 0);

        Func<int, int, bool> hasWireAt = color switch
        {
            1 => (x, y) => world.Tiles[x, y].WireRed,
            2 => (x, y) => world.Tiles[x, y].WireBlue,
            3 => (x, y) => world.Tiles[x, y].WireGreen,
            4 => (x, y) => world.Tiles[x, y].WireYellow,
            _ => (_, _) => false
        };

        // Junction box detector: returns junction type (0=Normal, 1=Left, 2=Right)
        // or -1 if the tile is not a junction box.
        WireTracer.JunctionDetector getJunction = (x, y) =>
        {
            var t = world.Tiles[x, y];
            if (t.Type != (int)TileType.JunctionBox) return -1;
            return t.U / 18; // frameX 0→Normal(0), 18→Left(1), 36→Right(2)
        };

        var network = WireTracer.Trace(hasWireAt, world.TilesWide, world.TilesHigh,
            location.X, location.Y, getJunction);

        return (network, color);
    }
}
