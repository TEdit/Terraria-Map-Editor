using TEdit.Editor.Undo;
using TEdit.Terraria;
using TEdit.Terraria.Objects;

namespace TEdit.Editor;

public static class SpritePlacer
{
    /// <summary>
    /// Place a sprite on the tile grid. Sets Type, U, V for each tile in the sprite footprint.
    /// </summary>
    public static void Place(SpriteItem sprite, int destinationX, int destinationY, ITileData world)
    {
        bool tree = sprite.Tile == (ushort)TileType.ChristmasTree;
        var tiles = tree ? null : sprite.GetTiles();

        for (int x = 0; x < sprite.SizeTiles.X; x++)
        {
            int tilex = x + destinationX;
            for (int y = 0; y < sprite.SizeTiles.Y; y++)
            {
                int tiley = y + destinationY;
                Tile curtile = world.Tiles[tilex, tiley];
                curtile.IsActive = true;
                curtile.Type = sprite.Tile;
                if (tree)
                {
                    curtile.U = (short)(x == 0 && y == 0 ? 10 : x);
                    curtile.V = (short)y;
                }
                else curtile.SetFrame(tiles[x, y].X, tiles[x, y].Y);
                world.Tiles[tilex, tiley] = curtile;
            }
        }
    }

    /// <summary>Place an entire sprite or leave the world untouched if any part is out of bounds.</summary>
    public static bool TryPlace(SpriteItem sprite, int x, int y, World world, ISelection selection,
        TilePicker picker, IUndoManager undo)
    {
        int width = sprite.SizeTiles.X, height = sprite.SizeTiles.Y;
        if (width <= 0 || height <= 0 || x < 0 || y < 0 ||
            x > world.TilesWide - width || y > world.TilesHigh - height ||
            !selection.IsValid(x, y) || !selection.IsValid(x + width - 1, y + height - 1)) return false;

        if (selection.IsActive)
            for (int tx = x; tx < x + width; tx++)
            for (int ty = y; ty < y + height; ty++)
                if (!selection.IsValid(tx, ty)) return false;

        for (int tx = x; tx < x + width; tx++)
        for (int ty = y; ty < y + height; ty++)
        {
            undo.SaveTile(world, tx, ty);
            if (!picker.ExtrasActive) continue;
            if (picker.Actuator) world.Tiles[tx, ty].Actuator = true;
            if (picker.ActuatorInActive) world.Tiles[tx, ty].InActive = true;
        }

        Place(sprite, x, y, world);
        for (int tx = x; tx < x + width; tx++)
        for (int ty = y; ty < y + height; ty++)
            world.RemoveOrphanedContainerAt(tx, ty);

        if (TileTypes.IsTileEntity(sprite.Tile))
        {
            var existing = world.GetTileEntityAtTile(x, y);
            if (existing == null || (ushort)existing.TileType != sprite.Tile)
                TileEntity.PlaceEntity(TileEntity.CreateForTile(world.Tiles[x, y], x, y, 0), world);
        }
        else if (TileTypes.IsChest(sprite.Tile) && world.GetChestAtTile(x, y) == null)
            world.Chests.Add(new Chest(x, y));
        else if (TileTypes.IsSign(sprite.Tile) && world.GetSignAtTile(x, y) == null)
            world.Signs.Add(new Sign(x, y, string.Empty));
        return true;
    }

    /// <summary>
    /// Clear all tiles in a sprite footprint.
    /// </summary>
    public static void ClearSprite(int anchorX, int anchorY, int sizeX, int sizeY, ITileData world)
    {
        for (int x = 0; x < sizeX; x++)
        {
            int tilex = x + anchorX;
            for (int y = 0; y < sizeY; y++)
            {
                int tiley = y + anchorY;
                Tile tile = world.Tiles[tilex, tiley];
                tile.ClearTile();
                world.Tiles[tilex, tiley] = tile;
            }
        }
    }
}
