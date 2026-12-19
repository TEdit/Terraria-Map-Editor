using System;
using System.Collections.Generic;
using System.Linq;
using TEdit.Editor.Search;
using TEdit.Properties;
using TEdit.Terraria;

namespace TEdit5.ViewModels.Inspect;

internal static class QueryChoices
{
    public static IEnumerable<QueryChoice> For(QueryCategory category, DocumentViewModel? document = null) => category switch
    {
        QueryCategory.Items => WorldConfiguration.ItemProperties.Where(i => i.Id > 0)
            .OrderBy(i => i.LocalizedName).Select(i => new QueryChoice(category, i.Id, i.LocalizedName, Identity: i.Name)),
        QueryCategory.Tiles => WorldConfiguration.TileBricks.Where(t => t.Id < WorldConfiguration.TileCount)
            .Select(t => new QueryChoice(category, t.Id, t.Id < 0 ? Language.common_air : t.LocalizedName, Identity: t.Name, Color: t.Color))
            .Concat(ModMaterial.Tiles(document?.World.TwldData, false).Select(m => new QueryChoice(category, m.Id, m.Name, Identity: m.Name, Color: m.Color)))
            .OrderBy(t => t.Name),
        QueryCategory.Walls => WorldConfiguration.WallProperties.Where(w => w.Id > 0 && w.Id < WorldConfiguration.WallCount)
            .Select(w => new QueryChoice(category, w.Id, w.LocalizedName, Identity: w.Name, Color: w.Color))
            .Concat(ModMaterial.Walls(document?.World.TwldData).Select(m => new QueryChoice(category, m.Id, m.Name, Identity: m.Name, Color: m.Color)))
            .OrderBy(w => w.Name),
        QueryCategory.Sprites => Sprites(document),
        QueryCategory.Liquids => [
            new(category, (int)LiquidType.Water, Language.LiquidType_Water),
            new(category, (int)LiquidType.Lava, Language.LiquidType_Lava),
            new(category, (int)LiquidType.Honey, Language.LiquidType_Honey),
            new(category, (int)LiquidType.Shimmer, Language.LiquidType_Shimmer)],
        QueryCategory.Wires => [
            new(category, 1, Language.menu_layers_wire_red),
            new(category, 2, Language.menu_layers_wire_blue),
            new(category, 3, Language.menu_layers_wire_green),
            new(category, 4, Language.menu_layers_wire_yellow)],
        _ => throw new ArgumentOutOfRangeException(nameof(category))
    };

    private static IEnumerable<QueryChoice> Sprites(DocumentViewModel? document)
    {
        var browser = document?.Inspection.GetSprites(document);
        var vanilla = WorldConfiguration.TileProperties.Where(t => t.IsFramed && t.Id >= 0 && t.Id < WorldConfiguration.TileCount)
            .Select(t => browser?.Tile((ushort)t.Id) ?? t);
        var mods = ModMaterial.Tiles(document?.World.TwldData, true).Select(m => browser?.Tile((ushort)m.Id)).OfType<TEdit.Terraria.Objects.TileProperty>();
        foreach (var tile in vanilla.Concat(mods).OrderBy(t => t.LocalizedName))
        {
            yield return new(QueryCategory.Sprites, tile.Id, tile.LocalizedName, Identity: tile.Name, Color: tile.Color);
            if (tile.Frames == null) continue;
            foreach (var frame in tile.Frames)
                yield return new(QueryCategory.Sprites, tile.Id,
                    $"{tile.LocalizedName} · {WorldConfiguration.GetLocalizedFrameName(tile, frame)}",
                    frame.UV, frame.ToString(), frame.Color.A > 0 ? frame.Color : tile.Color);
        }
    }
}
