using Microsoft.Xna.Framework;
using TEdit.Configuration;
using TEdit.Editor;
using TEdit.Terraria;

namespace TEdit5.Controls.WorldRenderEngine;

internal static class ShapePreview
{
    // Draw the enabled foreground material, or the wall for a wall-only brush.
    // Effects without a material keep the footprint highlight.
    internal static Tile? Sample(PaintModePreferences paint)
    {
        if (paint.IsEraser || paint.PaintMode != PaintMode.TileAndWall) return null;
        if (paint.TileStyleActive && paint.Tile is >= 0 and <= ushort.MaxValue)
            return new Tile
            {
                IsActive = true, Type = (ushort)paint.Tile,
                TileColor = paint.TilePaintActive ? (byte)paint.TileColor : (byte)0,
                InvisibleBlock = paint.EnableTileCoating && paint.TileCoatingEcho,
                FullBrightBlock = paint.EnableTileCoating && paint.TileCoatingIlluminant
            };
        if (paint.WallStyleActive && paint.Wall is > 0 and <= ushort.MaxValue)
            return new Tile
            {
                Wall = (ushort)paint.Wall,
                WallColor = paint.WallPaintActive ? (byte)paint.WallColor : (byte)0,
                InvisibleWall = paint.EnableWallCoating && paint.WallCoatingEcho,
                FullBrightWall = paint.EnableWallCoating && paint.WallCoatingIlluminant
            };
        return null;
    }

    internal static Rectangle Source(bool wall) => wall ? new(44, 44, 16, 16) : new(18, 18, 16, 16);
}
