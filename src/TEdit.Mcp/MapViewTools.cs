using System;
using System.ComponentModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using TEdit.Geometry;

namespace TEdit.Mcp;

[McpServerToolType]
internal sealed class MapViewTools(McpServerService server, InspectionSource source)
{
    [McpServerTool(Name = "get_map_view", ReadOnly = true, UseStructuredContent = true, OutputSchemaType = typeof(InspectionResult))]
    [Description("Inspect the current map center in tile coordinates, zoom, visible bounds, and layer options.")]
    public async Task<CallToolResult> GetView(CancellationToken token) => (await source.Read((_, vm) =>
        vm.Map.GetView(), token)).ToProtocol();

    [McpServerTool(Name = "set_map_view", UseStructuredContent = true, OutputSchemaType = typeof(InspectionResult))]
    [Description("Center the map on a world tile at the given zoom in pixels per tile, from 0.125 to 64.")]
    public async Task<CallToolResult> SetView(int x, int y, float zoom, CancellationToken token)
    {
        if (!server.Preferences.AllowEdits) return InspectionResult.EditingDisabled();
        var result = await source.Read((world, vm) =>
        {
            if (vm.Map.IsBusy) return InspectionResult.Error("busy");
            if (x < 0 || x >= world.TilesWide || y < 0 || y >= world.TilesHigh ||
                !float.IsFinite(zoom) || zoom is < 0.125f or > 64f)
                return InspectionResult.Error("invalid_view");
            return vm.Map.SetView(x, y, zoom);
        }, token);
        return result.ToProtocol();
    }

    [McpServerTool(Name = "set_map_view_option", UseStructuredContent = true, OutputSchemaType = typeof(InspectionResult))]
    [Description("Enable or disable a map layer. glowMasks and buffRadii update preferences. Other options apply to this session only. Use get_map_view for supported names. If capture reports busy, wait for get_status to report idle.")]
    public async Task<CallToolResult> SetOption(string option, bool enabled, CancellationToken token)
    {
        if (!server.Preferences.AllowEdits) return InspectionResult.EditingDisabled();
        var result = await source.Read((_, vm) =>
        {
            if (vm.Map.IsBusy) return InspectionResult.Error("busy");
            return vm.Map.SetOption(option, enabled);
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
            var map = vm.Map;
            if (map.IsCaptureBusy) return InspectionResult.Error("busy");
            return InspectionResult.Ok(map.CaptureAsync(new RectangleInt32(x, y, width, height), scale, token));
        }, token);
        if (captured.Data is not Task<byte[]?> render) return captured.ToProtocol();
        return await render is { } data
            ? new CallToolResult { Content = [ImageContentBlock.FromBytes(data, "image/png")] }
            : InspectionResult.Error("view_unavailable").ToProtocol();
    }

    [McpServerTool(Name = "load_world", UseStructuredContent = true, OutputSchemaType = typeof(InspectionResult))]
    [Description("Open a local .wld file in TEdit and bypass its legacy version warning. Files that need another confirmation return confirmation_required and can be opened in the editor. Requires edit access and an editor without unsaved world changes.")]
    public async Task<CallToolResult> LoadWorld(string path, CancellationToken token)
    {
        if (!server.Preferences.AllowEdits) return InspectionResult.EditingDisabled();

        // Require a local absolute path, excluding UNC and device paths.
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || path.Length < 4 ||
            (OperatingSystem.IsWindows() ? path[1] != ':' : path.StartsWith("//", StringComparison.Ordinal)) ||
            !Path.GetExtension(path).Equals(".wld", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
            return InspectionResult.Error("invalid_world_path").ToProtocol();
        return (await source.LoadWorld(Path.GetFullPath(path), token)).ToProtocol();
    }
}
