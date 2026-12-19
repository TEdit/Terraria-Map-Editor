using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TEdit.Geometry;
using TEdit.ViewModel;

namespace TEdit.Mcp;

internal sealed class WpfMapView(WorldViewModel vm) : IMcpMapView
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

    public bool IsBusy => false;

    public object GetView() => vm.GetMapView?.Invoke() is { } map
        ? new { camera = map.GetMapView(), options = Options.ToDictionary(item => item.Key, item => item.Value.Get(vm)) }
        : InspectionResult.Error("view_unavailable");

    public object SetView(int x, int y, float zoom)
    {
        if (vm.GetMapView?.Invoke() is not { } map) return InspectionResult.Error("view_unavailable");
        map.SetMapView(x, y, zoom);
        return map.GetMapView();
    }

    public object SetOption(string option, bool enabled)
    {
        if (string.IsNullOrEmpty(option) || !Options.TryGetValue(option, out var setting))
            return InspectionResult.Error("invalid_view_option");
        if (setting.Get(vm) != enabled) setting.Set(vm, enabled);
        return new { option, enabled = setting.Get(vm) };
    }

    public Task<byte[]?> CaptureAsync(RectangleInt32 area, int scale, CancellationToken token) =>
        Task.FromResult(vm.GetMapView?.Invoke()?.CaptureMapRegion(area, scale));
}
