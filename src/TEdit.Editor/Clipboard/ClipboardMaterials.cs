using System;
using System.Collections.Generic;
using System.Linq;
using TEdit.Terraria;
using TEdit.Terraria.TModLoader;

namespace TEdit.Editor.Clipboard;

// Virtual IDs are local to a world. Keep only names used by this schematic, never the source world.
internal sealed class ClipboardMaterials
{
    internal TwldData Source { get; } = new();
    private readonly HashSet<ushort> _tiles = [];
    private readonly HashSet<ushort> _walls = [];
    private readonly HashSet<string> _itemMods = new(StringComparer.OrdinalIgnoreCase);

    internal ClipboardMaterials(ClipboardBuffer buffer, TwldData world,
        Dictionary<ushort, string> tiles = null, Dictionary<ushort, string> walls = null)
    {
        void Require(string name)
        {
            if (!string.IsNullOrEmpty(name) && name != "Terraria") _itemMods.Add(name);
        }
        foreach (var chest in buffer.Chests)
        foreach (var item in chest.Items)
        {
            Require(item?.ModName);
            Require(item?.ModPrefixMod);
        }
        foreach (var entity in buffer.TileEntities)
        {
            Require(entity.ModName);
            Require(entity.ModPrefixMod);
            foreach (var item in entity.Items.Concat(entity.Dyes).Concat(entity.Misc))
            {
                Require(item?.ModName);
                Require(item?.ModPrefixMod);
            }
        }
        foreach (var cell in buffer.Tiles)
        {
            if (cell.IsActive && cell.Type >= WorldConfiguration.TileCount) _tiles.Add(cell.Type);
            if (cell.Wall >= WorldConfiguration.WallCount) _walls.Add(cell.Wall);
        }
        foreach (var id in _tiles)
        {
            var name = tiles?.GetValueOrDefault(id);
            if (world != null && world.VirtualTileIdToMapIndex.TryGetValue(id, out int i) && (uint)i < world.TileMap.Count)
                name = world.TileMap[i].FullName;
            if (name?.Split(':', 2) is not [var mod, var tile]) continue;
            Source.MapIndexToVirtualTileId.Add(Source.TileMap.Count, id);
            Source.VirtualTileIdToMapIndex.Add(id, Source.TileMap.Count);
            Source.TileMap.Add(new() { ModName = mod, Name = tile });
        }
        foreach (var id in _walls)
        {
            var name = walls?.GetValueOrDefault(id);
            if (world != null && world.VirtualWallIdToMapIndex.TryGetValue(id, out int i) && (uint)i < world.WallMap.Count)
                name = world.WallMap[i].FullName;
            if (name?.Split(':', 2) is not [var mod, var wall]) continue;
            Source.MapIndexToVirtualWallId.Add(Source.WallMap.Count, id);
            Source.VirtualWallIdToMapIndex.Add(id, Source.WallMap.Count);
            Source.WallMap.Add(new() { ModName = mod, Name = wall });
        }
    }

    internal ClipboardMapping Resolve(TwldData target)
    {
        if (_tiles.Count == 0 && _walls.Count == 0 && _itemMods.Count == 0) return null;
        var mapping = new ClipboardMapping
        {
            MissingMaterials = _tiles.Count != 0 || _walls.Count != 0,
            MissingItems = _itemMods.Count != 0
        };
        if (target == null) return mapping;
        var sourceTiles = TwldFile.BuildTileNameToVirtualIdMap(Source);
        var sourceWalls = TwldFile.BuildWallNameToVirtualIdMap(Source);
        foreach (var (id, index) in target.VirtualTileIdToMapIndex)
        {
            if ((uint)index >= target.TileMap.Count) continue;
            var tile = target.TileMap[index];
            if (sourceTiles.TryGetValue((tile.ModName, tile.Name), out var source))
                mapping.Tiles[source] = id;
        }
        foreach (var (id, index) in target.VirtualWallIdToMapIndex)
        {
            if ((uint)index >= target.WallMap.Count) continue;
            var wall = target.WallMap[index];
            if (sourceWalls.TryGetValue((wall.ModName, wall.Name), out var source))
                mapping.Walls[source] = id;
        }
        mapping.MissingMaterials = mapping.Tiles.Count != _tiles.Count || mapping.Walls.Count != _walls.Count;
        mapping.MissingItems = _itemMods.Count > 0 && !_itemMods.IsSubsetOf(TwldFile.GetUsedModNames(target)
            .Concat(target.TileMap.Select(t => t.ModName)).Concat(target.WallMap.Select(w => w.ModName)));
        return mapping;
    }
}

internal sealed class ClipboardMapping
{
    internal Dictionary<ushort, ushort> Tiles { get; } = [];
    internal Dictionary<ushort, ushort> Walls { get; } = [];
    internal bool MissingMaterials { get; set; }
    internal bool MissingItems { get; set; }
    internal bool Missing => MissingMaterials || MissingItems;

    internal bool MapTile(ref Tile cell)
    {
        if (!cell.IsActive || cell.Type < WorldConfiguration.TileCount) return true;
        if (!Tiles.TryGetValue(cell.Type, out var type)) return false;
        cell.Type = type;
        return true;
    }

    internal bool MapWall(ref Tile cell)
    {
        if (cell.Wall < WorldConfiguration.WallCount) return true;
        if (!Walls.TryGetValue(cell.Wall, out var wall)) return false;
        cell.Wall = wall;
        return true;
    }
}
