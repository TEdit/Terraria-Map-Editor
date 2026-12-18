using Microsoft.Xna.Framework;
using TEdit.Common;
using TEdit.Render;
using TEdit.Terraria;
using TEdit5.ViewModels;

namespace TEdit5.Controls.WorldRenderEngine;

internal static class WorldPixelChunks
{
    internal static TEditColor Background(World world, int y) =>
        WorldConfiguration.GlobalColors[y < 80 ? "Space" : y > world.TilesHigh - 192 ? "Hell" :
            y > world.RockLevel ? "Rock" : y > world.GroundLevel ? "Earth" : "Sky"];

    internal static Color TileColor(Tile tile, TEditColor background, LayerSettings? layers = null,
        PixelMap.Palette? palette = null)
    {
        return PixelMap.GetTileColor(tile, new Color(background.R, background.G, background.B),
            layers?.ShowWalls ?? true, layers?.ShowTiles ?? true, layers?.ShowLiquid ?? true,
            layers?.ShowRedWires ?? true, layers?.ShowBlueWires ?? true, layers?.ShowGreenWires ?? true,
            layers?.ShowYellowWires ?? true, layers?.ShowCoatings ?? true, palette: palette);
    }
}
