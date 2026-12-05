using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using TEdit.Geometry;
using TEdit.ViewModel;

namespace TEdit.Mcp;

[McpServerToolType]
internal sealed class MapViewTools(McpServerService server, InspectionSource source)
{
    private sealed record ViewOption(Func<WorldViewModel, bool> Get, Action<WorldViewModel, bool> Set);

    private static readonly Dictionary<string, ViewOption> Options = new(StringComparer.OrdinalIgnoreCase)
    {
        ["textures"] = new(vm => vm.ShowTextures, (vm, value) => vm.SetTextureVisibility(value, persist: false)),
        ["tiles"] = new(vm => vm.ShowTiles, (vm, value) => vm.ShowTiles = value),
        ["walls"] = new(vm => vm.ShowWalls, (vm, value) => vm.ShowWalls = value),
        ["backgrounds"] = new(vm => vm.ShowBackgrounds, (vm, value) => vm.ShowBackgrounds = value),
        ["liquid"] = new(vm => vm.ShowLiquid, (vm, value) => vm.ShowLiquid = value),
        ["coatings"] = new(vm => vm.ShowCoatings, (vm, value) => vm.ShowCoatings = value),
        ["actuators"] = new(vm => vm.ShowActuators, (vm, value) => vm.ShowActuators = value),
        ["redWires"] = new(vm => vm.ShowRedWires, (vm, value) => vm.ShowRedWires = value),
        ["blueWires"] = new(vm => vm.ShowBlueWires, (vm, value) => vm.ShowBlueWires = value),
        ["greenWires"] = new(vm => vm.ShowGreenWires, (vm, value) => vm.ShowGreenWires = value),
        ["yellowWires"] = new(vm => vm.ShowYellowWires, (vm, value) => vm.ShowYellowWires = value),
        ["grid"] = new(vm => vm.ShowGrid, (vm, value) => vm.ShowGrid = value),
        ["points"] = new(vm => vm.ShowPoints, (vm, value) => vm.ShowPoints = value),
        ["worldBorder"] = new(vm => vm.ShowWorldBorder, (vm, value) => vm.SetWorldBorderVisibility(value, persist: false)),
        ["worldBorderOverlay"] = new(vm => vm.WorldBorderOverlay, (vm, value) => vm.WorldBorderOverlay = value),
        ["nbtOverlay"] = new(vm => vm.ShowNbtOverlay, (vm, value) => vm.ShowNbtOverlay = value),
        ["glowMasks"] = new(vm => vm.ShowGlowMasks, (vm, value) => vm.ShowGlowMasks = value),
        ["buffRadii"] = new(vm => vm.ShowBuffRadii, (vm, value) => vm.ShowBuffRadii = value)
    };

    [McpServerTool(Name = "get_map_view", ReadOnly = true, UseStructuredContent = true, OutputSchemaType = typeof(InspectionResult))]
    [Description("Inspect the current map center in tile coordinates, zoom, visible bounds, and layer options.")]
    public async Task<CallToolResult> GetView(CancellationToken token) => (await source.Read((_, vm) =>
        vm.GetMapView?.Invoke() is { } map
            ? new { camera = map.GetMapView(), options = Options.ToDictionary(item => item.Key, item => item.Value.Get(vm)) }
            : InspectionResult.Error("view_unavailable"), token)).ToProtocol();

    [McpServerTool(Name = "set_map_view", UseStructuredContent = true, OutputSchemaType = typeof(InspectionResult))]
    [Description("Center the map on a world tile at the given zoom in pixels per tile, from 0.125 to 64.")]
    public async Task<CallToolResult> SetView(int x, int y, float zoom, CancellationToken token)
    {
        if (!server.Preferences.AllowEdits) return InspectionResult.EditingDisabled();
        var result = await source.Read((world, vm) =>
        {
            if (x < 0 || x >= world.TilesWide || y < 0 || y >= world.TilesHigh ||
                !float.IsFinite(zoom) || zoom is < 0.125f or > 64f)
                return InspectionResult.Error("invalid_view");
            if (vm.GetMapView?.Invoke() is not { } map) return InspectionResult.Error("view_unavailable");
            map.SetMapView(x, y, zoom);
            return map.GetMapView();
        }, token);
        return result.ToProtocol();
    }

    [McpServerTool(Name = "set_map_view_option", UseStructuredContent = true, OutputSchemaType = typeof(InspectionResult))]
    [Description("Enable or disable one map layer option for this editor session. Use get_map_view for supported names. Some options refresh the map in the background. If capture reports busy, wait for get_status to report idle.")]
    public async Task<CallToolResult> SetOption(string option, bool enabled, CancellationToken token)
    {
        if (!server.Preferences.AllowEdits) return InspectionResult.EditingDisabled();
        var result = await source.Read((_, vm) =>
        {
            if (string.IsNullOrEmpty(option) || !Options.TryGetValue(option, out var setting))
                return InspectionResult.Error("invalid_view_option");
            if (setting.Get(vm) != enabled) setting.Set(vm, enabled);
            return new { option, enabled = setting.Get(vm) };
        }, token);
        return result.ToProtocol();
    }

    [McpServerTool(Name = "capture_world_region", ReadOnly = true)]
    [Description("Return a PNG of a world rectangle in tile coordinates, with 1–32 pixels per tile and up to 1024 pixels per side. Uses the current layer options and the capture scale as the zoom level. Omits editor tools, filters, buff radii, and parallax backgrounds.")]
    public async Task<CallToolResult> CaptureRegion(int x, int y, int width, int height, CancellationToken token, int scale = 8)
    {
        var captured = await source.Read((world, vm) =>
        {
            if (scale is < 1 or > 32 || x < 0 || y < 0 || width < 1 || height < 1 ||
                width > 1024 / scale || height > 1024 / scale ||
                x > world.TilesWide - width || y > world.TilesHigh - height)
                return InspectionResult.Error("invalid_region");
            var png = vm.GetMapView?.Invoke()?.CaptureMapRegion(new RectangleInt32(x, y, width, height), scale);
            return png != null ? InspectionResult.Ok(png) : InspectionResult.Error("view_unavailable");
        }, token);
        return captured.Data is byte[] data
            ? new CallToolResult { Content = [ImageContentBlock.FromBytes(data, "image/png")] }
            : captured.ToProtocol();
    }

    [McpServerTool(Name = "load_world", UseStructuredContent = true, OutputSchemaType = typeof(InspectionResult))]
    [Description("Open a local .wld file in TEdit and bypass its legacy version warning. Files that need another confirmation return confirmation_required and can be opened in the editor. Requires edit access and an editor without unsaved world changes.")]
    public async Task<CallToolResult> LoadWorld(string path, CancellationToken token)
    {
        if (!server.Preferences.AllowEdits) return InspectionResult.EditingDisabled();

        // Accept absolute paths rooted at a drive letter. UNC and device paths are excluded.
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || path.Length < 4 ||
            path[1] != ':' || !Path.GetExtension(path).Equals(".wld", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
            return InspectionResult.Error("invalid_world_path").ToProtocol();
        return (await source.LoadWorld(Path.GetFullPath(path), token)).ToProtocol();
    }
}
