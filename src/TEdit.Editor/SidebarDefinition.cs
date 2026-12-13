using System;
using System.Collections.Generic;
using System.Linq;

namespace TEdit.ViewModel;

public sealed record SidebarDefinition(SidebarTab Id, string NameKey, string? Symbol = null,
    string? ShortNameKey = null, string? GeometryKey = null)
{
    public string GroupKey { get; init; } = string.Empty;
    public (byte R, byte G, byte B) Color { get; init; }

    public static bool CanHide(SidebarTab id) =>
        Enum.IsDefined(id) && id is not (SidebarTab.WorldProperties or SidebarTab.Sprites or SidebarTab.Clipboard);

    public static IEnumerable<SidebarDefinition> Ordered(IEnumerable<SidebarTab> preferred)
    {
        var definitions = DefaultOrder.ToDictionary(panel => panel.Id);
        return preferred.Where(definitions.ContainsKey).Concat(DefaultOrder.Select(panel => panel.Id))
            .Distinct().Select(id => definitions[id]);
    }

    private static IEnumerable<SidebarDefinition> Group(string group, byte r, byte g, byte b, params SidebarDefinition[] panels) =>
        panels.Select(panel => panel with { GroupKey = group, Color = (r, g, b) });

    public static readonly IReadOnlyList<SidebarDefinition> DefaultOrder =
    [
        .. Group("sidebar_group_world", 0xAA, 0xCD, 0xFA,
            new SidebarDefinition(SidebarTab.WorldProperties, "editor_tabs_worldproperties", "Globe20", "sidebar_group_world")),
        .. Group("sidebar_group_edit", 0xFF, 0xCB, 0x91,
            new(SidebarTab.Palette, "sidebar_palette_tooltip", "PaintBrush20"),
            new(SidebarTab.SpecialTiles, "editor_tabs_special", ShortNameKey: "sidebar_short_tiles", GeometryKey: "ChestIconGeometry"),
            new(SidebarTab.Sprites, "editor_tabs_sprites", "Couch20"),
            new(SidebarTab.Clipboard, "editor_tabs_clipboard", "Clipboard20"),
            new(SidebarTab.History, "history_title", "History20", "sidebar_short_history")),
        .. Group("sidebar_group_inspect", 0xF5, 0xAF, 0xC5,
            new(SidebarTab.Find, "sidebar_find_tooltip", "Search20"),
            new(SidebarTab.Filter, "sidebar_filter_tooltip", "Filter20"),
            new(SidebarTab.Analysis, "editor_tabs_analysis", "ChartMultiple20"),
            new(SidebarTab.TileEntities, "editor_tabs_tileentities", ShortNameKey: "sidebar_short_entities", GeometryKey: "TileEntityIconGeometry"),
            new(SidebarTab.NbtExplorer, "nbt_explorer_title", "Database20", "sidebar_short_nbt")),
        .. Group("sidebar_group_characters", 0x9D, 0xDD, 0xC0,
            new(SidebarTab.Npc, "editor_tabs_npc", "People20", "sidebar_short_npcs"),
            new(SidebarTab.Bestiary, "tool_bestiary_title", "Trophy20"),
            new(SidebarTab.Banners, "editor_tabs_banners", GeometryKey: "BannerIconGeometry")),
        .. Group("sidebar_group_creative", 0xE9, 0xE2, 0x94,
            new(SidebarTab.Creative, "editor_tabs_creative", "Sparkle20", "sidebar_short_powers"),
            new(SidebarTab.PlayerEditor, "player_editor_tooltip", ShortNameKey: "sidebar_short_player", GeometryKey: "PlayerIconGeometry")),
        .. Group("sidebar_group_scripts", 0xCD, 0xB6, 0xF7,
            new SidebarDefinition(SidebarTab.Scripting, "sidebar_scripting_tooltip", "Code20", "sidebar_group_scripts"))
    ];
}
