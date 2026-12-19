using System.Collections.Generic;
using TEdit.Common;
using TEdit.Terraria;
using TEdit.Terraria.TModLoader;

namespace TEdit.Editor.Search;

// Global lists keep entries from previous worlds. Only the active .twld maps
// identify the current owner of each virtual ID.
public readonly record struct ModMaterial(int Id, string Name, TEditColor Color)
{
    public static IEnumerable<ModMaterial> Tiles(TwldData? data, bool? framed)
    {
        if (data == null) yield break;
        foreach (var (id, index) in data.VirtualTileIdToMapIndex)
        {
            if (id < WorldConfiguration.TileCount || (uint)index >= data.TileMap.Count) continue;
            var tile = data.TileMap[index];
            if (framed.HasValue && tile.FrameImportant != framed.Value) continue;
            var name = tile.FullName;
            var current = id < WorldConfiguration.TileProperties.Count ? WorldConfiguration.TileProperties[id] : null;
            yield return current?.Name == name ? new(id, current.LocalizedName, current.Color)
                : new(id, name, TwldFile.GenerateModColor(name));
        }
    }

    public static IEnumerable<ModMaterial> Walls(TwldData? data)
    {
        if (data == null) yield break;
        foreach (var (id, index) in data.VirtualWallIdToMapIndex)
        {
            if (id < WorldConfiguration.WallCount || (uint)index >= data.WallMap.Count) continue;
            var name = data.WallMap[index].FullName;
            var current = id < WorldConfiguration.WallProperties.Count ? WorldConfiguration.WallProperties[id] : null;
            yield return current?.Name == name ? new(id, current.LocalizedName, current.Color)
                : new(id, name, TwldFile.GenerateModColor(name));
        }
    }
}
