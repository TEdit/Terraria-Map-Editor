using System;
using System.Collections.Generic;
using System.Linq;
using TEdit.Properties;
using TEdit5.Services;

namespace TEdit5.ViewModels.Tools;

internal enum SettingKind { Toggle, Choice, Slider, Path, Shortcut }

internal sealed record SettingRow(string Label, string Description, SettingKind Kind, string? Layer = null, ShortcutDefinition? Shortcut = null);

public sealed partial class SettingsViewModel
{
    internal Dictionary<string, List<SettingRow>> Categories { get; } = new();
    public LayerSettings Layers { get; } = new();
    public string PanelsTitle => Language.ResourceManager.GetString("sidebar_panels_title", Language.Culture)!;
    public string McpTitle => Language.ResourceManager.GetString("settings_mcp", Language.Culture)!;

    private static void CopyLayers(LayerSettings from, LayerSettings to)
    {
        to.ColorMode = from.ColorMode;
        to.TextureVisibilityZoomLevel = from.TextureVisibilityZoomLevel;
        to.ShowTextures = from.ShowTextures;
        to.ShowGrid = from.ShowGrid;
        to.ShowAllWeaponRackItems = from.ShowAllWeaponRackItems;
        to.GridSpacingX = from.GridSpacingX;
        to.GridSpacingY = from.GridSpacingY;
        to.GridOffsetX = from.GridOffsetX;
        to.GridOffsetY = from.GridOffsetY;
        to.HighQualityBrushPreview = from.HighQualityBrushPreview;
        to.SpriteThumbnailSize = from.SpriteThumbnailSize;
        to.FilterMode = from.FilterMode;
        to.FilterDarkenAmount = from.FilterDarkenAmount;
        to.ShowBackgrounds = from.ShowBackgrounds;
        to.ShowWalls = from.ShowWalls;
        to.ShowTiles = from.ShowTiles;
        to.ShowCoatings = from.ShowCoatings;
        to.ShowLiquid = from.ShowLiquid;
        to.ShowActuators = from.ShowActuators;
        to.ShowRedWires = from.ShowRedWires;
        to.ShowBlueWires = from.ShowBlueWires;
        to.ShowGreenWires = from.ShowGreenWires;
        to.ShowYellowWires = from.ShowYellowWires;
        to.ShowWireTransparency = from.ShowWireTransparency;
        to.ShowPoints = from.ShowPoints;
        to.MinimapBackground = from.MinimapBackground;
    }

    internal bool Matches(string category, SettingRow row) =>
        Matches(category) || Matches(row.Label) || Matches(row.Description);

    internal bool HasMatches(string category) =>
        Categories.TryGetValue(category, out var rows) && rows.Any(row => Matches(category, row));

    private void BuildCatalog()
    {
        var category = Language.settings_category_general;
        void Add(string key, SettingKind kind = SettingKind.Toggle, string? layer = null)
        {
            string Label(string suffix) => Language.ResourceManager.GetString("settings_" + key + suffix, Language.Culture)!;
            if (!Categories.TryGetValue(category, out var rows)) Categories[category] = rows = [];
            var description = layer == nameof(UpdateMode) && DesktopStartup.CurrentDistribution == DesktopStartup.Distribution.Zip
                ? Language.settings_update_zip_desc : Label("_desc");
            rows.Add(new(Label(""), description, kind, layer));
        }

        Add("update_mode", SettingKind.Choice, nameof(UpdateMode));
        Add("update_channel", SettingKind.Choice, nameof(UpdateChannel));
        Add("autosave", layer: nameof(Autosave));
        Add("max_backups", SettingKind.Slider, nameof(MaxBackups));
        Add("show_news", layer: nameof(ShowNews));
        Add("show_splash_screen", layer: nameof(ShowSplashScreen));
        Add("show_crash_report_prompt", layer: nameof(ShowCrashReportPrompt));
        Add("show_all_weapon_rack_items", layer: nameof(Layers.ShowAllWeaponRackItems));

        category = Language.settings_category_rendering;
        Add("color_mode", SettingKind.Choice, nameof(Layers.ColorMode));
        Add("texture_zoom", SettingKind.Slider, nameof(Layers.TextureVisibilityZoomLevel));
        Add("sprite_thumbnail", SettingKind.Slider, nameof(Layers.SpriteThumbnailSize));
        Add("enable_mica", layer: nameof(EnableMica));
        Add("brush_preview", layer: nameof(Layers.HighQualityBrushPreview));

        category = Language.settings_category_layers;
        Add("show_textures", layer: nameof(Layers.ShowTextures));
        Add("show_grid", layer: nameof(Layers.ShowGrid));
        Add("grid_spacing_x", SettingKind.Slider, nameof(Layers.GridSpacingX));
        Add("grid_spacing_y", SettingKind.Slider, nameof(Layers.GridSpacingY));
        Add("grid_offset_x", SettingKind.Slider, nameof(Layers.GridOffsetX));
        Add("grid_offset_y", SettingKind.Slider, nameof(Layers.GridOffsetY));
        Add("show_backgrounds", layer: nameof(Layers.ShowBackgrounds));
        Add("show_walls", layer: nameof(Layers.ShowWalls));
        Add("show_tiles", layer: nameof(Layers.ShowTiles));
        Add("show_coatings", layer: nameof(Layers.ShowCoatings));
        Add("show_liquid", layer: nameof(Layers.ShowLiquid));
        Add("show_actuators", layer: nameof(Layers.ShowActuators));
        Add("show_red_wires", layer: nameof(Layers.ShowRedWires));
        Add("show_blue_wires", layer: nameof(Layers.ShowBlueWires));
        Add("show_green_wires", layer: nameof(Layers.ShowGreenWires));
        Add("show_yellow_wires", layer: nameof(Layers.ShowYellowWires));
        Add("show_all_wires", layer: nameof(Layers.ShowAllWires));
        Add("wire_transparency", layer: nameof(Layers.ShowWireTransparency));
        Add("show_points", layer: nameof(Layers.ShowPoints));
        Add("minimap_background", layer: nameof(Layers.MinimapBackground));

        category = Language.settings_category_filter;
        Add("filter_mode", SettingKind.Choice, nameof(Layers.FilterMode));
        Add("darken_amount", SettingKind.Slider, nameof(Layers.FilterDarkenAmount));
        Categories[category].Add(new(Language.settings_filter_vanilla_world, Language.settings_filter_world_desc,
            SettingKind.Toggle, nameof(FilterVanillaWorldContent)));
        Categories[category].Add(new(Language.settings_filter_tmodloader_world, Language.settings_filter_world_desc,
            SettingKind.Toggle, nameof(FilterTModLoaderWorldContent)));
        category = Language.settings_category_scripting;
        Add("script_timeout", SettingKind.Slider, nameof(ScriptTimeoutSeconds));
        category = Language.settings_category_privacy;
        Categories[category] = [new SettingRow(_reportingConfigured ? Language.settings_error_reporting :
                Language.ResourceManager.GetString("telemetry_local_interest", Language.Culture)!,
            Language.ResourceManager.GetString(_reportingConfigured ? "telemetry_avalonia_details" : "telemetry_local_only", Language.Culture)!,
            SettingKind.Toggle, nameof(EnableTelemetry))];

        category = Language.settings_category_paths;
        Add("terraria_path", SettingKind.Path, nameof(TerrariaPath));
        Add("steam_worlds_path", SettingKind.Path, nameof(SteamWorldsPath));
        Add("steam_workshop_path", SettingKind.Path, nameof(SteamWorkshopPath));
        Add("mod_folder", SettingKind.Path, nameof(ModFolder));

        foreach (var group in ShortcutBindings.Definitions.GroupBy(item => item.Category))
        {
            category = string.Format(Language.settings_category_keybindings_format, group.Key);
            Categories[category] = group.OrderBy(item => item.Label, StringComparer.CurrentCultureIgnoreCase)
                .Select(item => new SettingRow(item.Label, item.Description, SettingKind.Shortcut, Shortcut: item)).ToList();
        }
        category = string.Format(Language.settings_category_keybindings_format, Language.input_category_tools);
        Add("picker_hold_threshold", SettingKind.Slider, nameof(PickerHoldThresholdMs));
        if (OperatingSystem.IsBrowser() || OperatingSystem.IsAndroid()) RemoveDesktopRows();
    }

    // These settings control the installed app, its native window or folders outside the page.
    private void RemoveDesktopRows()
    {
        foreach (var (category, rows) in Categories.ToArray())
        {
            rows.RemoveAll(row => row.Layer is nameof(UpdateMode) or nameof(UpdateChannel) or nameof(ShowNews)
                or nameof(ShowSplashScreen) or nameof(ShowCrashReportPrompt) or nameof(EnableMica)
                or nameof(ScriptTimeoutSeconds) or nameof(EnableTelemetry) or nameof(TerrariaPath)
                or nameof(SteamWorldsPath) or nameof(SteamWorkshopPath) or nameof(ModFolder));
            if (rows.Count == 0) Categories.Remove(category);
        }
    }
}
