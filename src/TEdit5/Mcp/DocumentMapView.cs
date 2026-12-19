using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TEdit.Geometry;
using TEdit5.ViewModels;

namespace TEdit.Mcp;

internal sealed class DocumentMapView(DocumentViewModel vm) : IMcpMapView
{
    private sealed record ViewOption(Func<LayerSettings, bool> Get, Action<LayerSettings, bool> Set, bool Persist = false);

    private static readonly Dictionary<string, ViewOption> Options = new(StringComparer.OrdinalIgnoreCase)
    {
        ["textures"] = new(vm => vm.ShowTextures, (vm, value) => vm.ShowTextures = value),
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
        ["worldBorder"] = new(vm => vm.ShowWorldBorder, (vm, value) => vm.ShowWorldBorder = value),
        ["worldBorderOverlay"] = new(vm => vm.WorldBorderOverlay, (vm, value) => vm.WorldBorderOverlay = value),
        ["nbtOverlay"] = new(vm => vm.ShowNbtOverlay, (vm, value) => vm.ShowNbtOverlay = value),
        // These two WPF toggles write directly to user settings.
        ["glowMasks"] = new(vm => vm.ShowGlowMasks, (vm, value) => vm.ShowGlowMasks = value, Persist: true),
        ["buffRadii"] = new(vm => vm.ShowBuffRadii, (vm, value) => vm.ShowBuffRadii = value, Persist: true)
    };

    public bool IsBusy => vm.Paste != null;
    // An asynchronous render would keep the read lease across pointer release.
    public bool IsCaptureBusy => vm.ToolSelection.IsResizingSelection ||
        vm.ToolSelection.ActiveTool is TEdit5.Editor.DocumentTool { IsPressed: true };

    public object GetView() => vm.GetMapView?.Invoke() is { } camera
        ? new { camera, options = Options.ToDictionary(item => item.Key, item => item.Value.Get(vm.Layers)) }
        : InspectionResult.Error("view_unavailable");

    public object SetView(int x, int y, float zoom)
    {
        if (vm.SetMapView == null || vm.GetMapView == null) return InspectionResult.Error("view_unavailable");
        vm.SetMapView(x, y, zoom);
        return vm.GetMapView();
    }

    public object SetOption(string option, bool enabled)
    {
        if (string.IsNullOrEmpty(option) || !Options.TryGetValue(option, out var setting))
            return InspectionResult.Error("invalid_view_option");
        if (setting.Get(vm.Layers) != enabled)
        {
            if (setting.Persist) setting.Set(vm.Layers, enabled);
            else vm.Layers.SetForSession(setting.Set, enabled);
        }
        return new { option, enabled = setting.Get(vm.Layers) };
    }

    public async Task<byte[]?> CaptureAsync(RectangleInt32 area, int scale, CancellationToken token)
    {
        if (vm.CaptureMapRegionAsync is not { } capture) return null;
        // Keep the read lease until the asynchronous render finishes.
        vm.Session.Operations.TryAcquire(false, null, out var operation, "MCP capture", allowReentry: true);
        if (operation == null) return null;
        using (operation)
        using (operation.Enter())
            return await capture(area, scale, token);
    }
}
