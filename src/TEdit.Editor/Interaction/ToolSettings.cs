using System;
using System.Collections.Generic;
using ReactiveUI;
using TEdit.Configuration;
using TEdit.Geometry;

namespace TEdit.Editor.Interaction;

public sealed class ToolSettings(TilePicker picker, BrushSettings brush) : ReactiveObject
{
    public SelectionOptions Selection { get; } = new();
    public MorphToolOptions Morph { get; } = new();
    public string? PointName { get; set; }
    public Func<long> TickCount { get; init; } = () => Environment.TickCount64;
    public Random Random { get; init; } = Random.Shared;

    public WireRoutingPreferences PencilRouting { get; set; } = new(false, WireRoutingMode.Elbow90, null);
    public WireRoutingPreferences BrushRouting { get; set; } = new(false, WireRoutingMode.Elbow90, null);
    public bool IsBrush { get; private set; }
    public bool CanRoute { get; private set; }
    private EditorTool? _selected;

    public void Select(EditorTool? tool)
    {
        if (ReferenceEquals(_selected, tool)) return;
        Selection.CancelPolygon();
        _selected = tool;
        CancelRoute();
        IsBrush = tool is BrushTool;
        CanRoute = IsBrush || tool is PencilTool;
    }

    public WireRoutingPreferences ActiveRouting
    {
        get => IsBrush ? BrushRouting : PencilRouting;
        set
        {
            if (IsBrush) BrushRouting = value;
            else PencilRouting = value;
        }
    }

    public WireRoutingMode? RoutingMode => ActiveRouting.Enabled ? ActiveRouting.ValidMode : null;
    public bool? VerticalFirst => ActiveRouting.VerticalFirst;
    public bool IsRouting => CanRoute && picker.PaintMode != PaintMode.Liquid && RoutingMode != null;
    public bool IsWireMode90 => RoutingMode == WireRoutingMode.Elbow90;
    public bool IsWireMode45 => RoutingMode == WireRoutingMode.Miter45;
    public bool WireChainMode { get; set; } = true;
    private Vector2Int32? _routeAnchor;
    public Vector2Int32? RouteAnchor
    {
        get => _routeAnchor;
        internal set => this.RaiseAndSetIfChanged(ref _routeAnchor, value);
    }

    public List<Vector2Int32> CalculateRoute(Vector2Int32 end)
    {
        if (!IsRouting || RouteAnchor is not { } anchor) return [];
        bool vertical = VerticalFirst ?? WireRouter.DetectVerticalFirst(anchor, end);
        if (IsBrush)
            return IsWireMode90
                ? WireRouter.RouteBus90(anchor, end, brush.Width, brush.Height, vertical)
                : WireRouter.RouteBusMiter(anchor, end, brush.Width, brush.Height, vertical);
        if (IsWireMode90) return WireRouter.Route90(anchor, end, vertical);
        return picker.PaintMode == PaintMode.Track ? WireRouter.RouteMiterThin(anchor, end, vertical)
            : WireRouter.RouteMiter(anchor, end, vertical);
    }

    public bool CancelRoute()
    {
        bool anchored = RouteAnchor != null;
        RouteAnchor = null;
        return anchored;
    }
}
