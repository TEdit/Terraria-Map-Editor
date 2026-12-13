using System;
using System.Collections.Generic;
using System.Linq;
using TEdit.Editor.Undo;
using TEdit.Terraria;
using TEdit.Terraria.Objects;

namespace TEdit.Scripting.Api;

public class SpriteApi
{
    private readonly World _world;
    private readonly IUndoManager _undo;

    // Desktop WPF updates its global collection under a lock as textures load.
    // A document host can supply its own complete, unfiltered sprite catalog.
    internal IReadOnlyList<SpriteSheet>? Sheets { get; }
    private IReadOnlyList<SpriteSheet> Catalog => Sheets ?? WorldConfiguration.Sprites2;
    private static object Sync(IReadOnlyList<SpriteSheet>? sheets) => sheets ?? WorldConfiguration.Sprites2Lock;

    public SpriteApi(World world, IUndoManager undo, IReadOnlyList<SpriteSheet>? sheets = null)
    {
        _world = world;
        _undo = undo;
        Sheets = sheets;
    }

    internal static SpriteItem? FindStyle(IReadOnlyList<SpriteSheet>? sheets, int tileId, int style)
    {
        lock (Sync(sheets))
            return (sheets ?? WorldConfiguration.Sprites2).FirstOrDefault(sheet => sheet.Tile == tileId)?
                .Styles.FirstOrDefault(item => item.Style == style);
    }

    /// <summary>
    /// List all sprite sheets with tile ID, name, and style count.
    /// </summary>
    public object[] ListSprites()
    {
        lock (Sync(Sheets))
        {
            return Catalog
                .Select(s => new { tileId = (int)s.Tile, name = s.Name ?? "", styleCount = s.Styles.Count })
                .ToArray<object>();
        }
    }

    /// <summary>
    /// Get all styles for a given tile type.
    /// </summary>
    public object[] GetStyles(int tileId)
    {
        lock (Sync(Sheets))
        {
            var sheet = Catalog.FirstOrDefault(s => s.Tile == tileId);
            if (sheet == null) return Array.Empty<object>();

            return sheet.Styles
                .Select(s => new
                {
                    index = s.Style,
                    name = s.Name ?? "",
                    width = (int)s.SizeTiles.X,
                    height = (int)s.SizeTiles.Y
                })
                .ToArray<object>();
        }
    }

    /// <summary>
    /// Place a sprite by tile ID and style index at (x, y).
    /// Returns true if placement succeeded.
    /// </summary>
    public bool Place(int tileId, int styleIndex, int x, int y)
    {
        var sprite = FindStyle(Sheets, tileId, styleIndex);
        return sprite != null && PlaceSprite(sprite, x, y);
    }

    /// <summary>
    /// Place a sprite by name (first matching style) at (x, y).
    /// Returns true if placement succeeded.
    /// </summary>
    public bool PlaceByName(string name, int x, int y)
    {
        SpriteItem? sprite = null;
        lock (Sync(Sheets))
        {
            foreach (var sheet in Catalog)
            {
                // Match sheet name or style name
                if (string.Equals(sheet.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    sprite = sheet.Default;
                    break;
                }

                var match = sheet.Styles.FirstOrDefault(
                    s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
                if (match != null)
                {
                    sprite = match;
                    break;
                }
            }
        }

        if (sprite == null) return false;
        return PlaceSprite(sprite, x, y);
    }

    internal bool PlaceSprite(SpriteItem sprite, int x, int y)
    {
        // Bounds check entire footprint
        int w = sprite.SizeTiles.X;
        int h = sprite.SizeTiles.Y;
        if (!_world.ValidTileLocation(x, y) ||
            !_world.ValidTileLocation(x + w - 1, y + h - 1))
            return false;

        // Save undo for all tiles in footprint
        for (int tx = 0; tx < w; tx++)
            for (int ty = 0; ty < h; ty++)
                _undo.SaveTile(_world, x + tx, y + ty);

        // Place sprite tiles using the ITileData overload (no WPF dependency)
        TEdit.Editor.SpritePlacer.Place(sprite, x, y, _world);

        // Create entities (chests, signs, tile entities) at anchor position
        CreateEntities(x, y, sprite);

        return true;
    }

    private void CreateEntities(int x, int y, SpriteItem sprite)
    {
        // Only create entities at the anchor (top-left) position
        int tileType = sprite.Tile;

        if (TileTypes.IsChest(tileType))
        {
            if (_world.IsAnchor(x, y) && _world.GetChestAtTile(x, y, true) == null)
                _world.Chests.Add(new Chest(x, y));
        }
        else if (TileTypes.IsSign(tileType))
        {
            if (_world.IsAnchor(x, y) && _world.GetSignAtTile(x, y, true) == null)
                _world.Signs.Add(new Sign(x, y, string.Empty));
        }
        else if (TileTypes.IsTileEntity(tileType))
        {
            if (_world.IsAnchor(x, y) && _world.GetTileEntityAtTile(x, y, true) == null)
            {
                var tile = _world.Tiles[x, y];
                var te = TileEntity.CreateForTile(tile, x, y, 0);
                TileEntity.PlaceEntity(te, _world);
            }
        }
    }
}
