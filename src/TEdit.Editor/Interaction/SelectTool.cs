using System;
using System.Collections.Generic;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using TEdit.Editor.Session;
using TEdit.Editor.Undo;
using TEdit.Geometry;
using TEdit.Terraria;

namespace TEdit.Editor.Interaction;

public enum SelectionShape { Rectangle, Ellipse, Lasso, Polygon, Brush, Wand, Move }
public enum WandMatch { Tile, Wall, TilePaint, WallPaint, Liquid, Exact }
public enum SelectionAction { Invert, Grow, Shrink, Border, FromMask }

public sealed partial class SelectionOptions : ReactiveObject
{
    private SelectionShape _shape;
    public SelectionShape Shape
    {
        get => _shape;
        set
        {
            if (_shape == value) return;
            CancelPolygon();
            this.RaiseAndSetIfChanged(ref _shape, value);
            this.RaisePropertyChanged(nameof(IsWand));
            this.RaisePropertyChanged(nameof(IsBrush));
            this.RaisePropertyChanged(nameof(IsPolygon));
            this.RaisePropertyChanged(nameof(CanCombine));
        }
    }

    [Reactive] private SelectionCombine _combine;
    private SelectionCombine? _gestureCombine;
    public SelectionCombine? GestureCombine
    {
        get => _gestureCombine;
        internal set => this.RaiseAndSetIfChanged(ref _gestureCombine, value);
    }

    public SelectionCombine EffectiveCombine(ToolModifiers modifiers) => GestureCombine ?? (modifiers switch
    {
        ToolModifiers.Shift => SelectionCombine.Add,
        ToolModifiers.Alt => SelectionCombine.Subtract,
        ToolModifiers.Shift | ToolModifiers.Alt => SelectionCombine.Intersect,
        ToolModifiers.Control | ToolModifiers.Alt => SelectionCombine.Xor,
        ToolModifiers.Control | ToolModifiers.Shift => SelectionCombine.Replace,
        _ => Combine
    });

    [Reactive] private WandMatch _match;
    [Reactive] private bool _contiguous = true;
    [Reactive] private int _radius = 2;
    private int _adjustment = 1;
    public int Adjustment
    {
        get => _adjustment;
        set => this.RaiseAndSetIfChanged(ref _adjustment, Math.Clamp(value, 1, 9999));
    }
    public bool IsWand => Shape == SelectionShape.Wand;
    public bool IsBrush => Shape == SelectionShape.Brush;
    public bool IsPolygon => Shape == SelectionShape.Polygon;
    public bool CanCombine => Shape != SelectionShape.Move;
    internal List<Vector2Int32> Vertices { get; } = [];
    public IReadOnlyList<Vector2Int32> Path => Vertices;
    public void CancelPolygon()
    {
        if (Vertices.Count == 0) return;
        Vertices.Clear();
        GestureCombine = null;
        this.RaisePropertyChanged(nameof(Path));
    }

    internal void AddVertex(Vector2Int32 vertex)
    {
        if (Vertices.Count > 0 && Vertices[^1] == vertex) return;
        Vertices.Add(vertex);
        this.RaisePropertyChanged(nameof(Path));
    }

    public void Apply(EditorSession doc, SelectionAction action)
    {
        using var operation = doc.EnterMutation();
        CancelPolygon();
        var before = SelectionHistoryState.Capture(doc.Selection);
        var current = doc.Selection.Region;
        var world = doc.World;
        var bounds = new RectangleInt32(0, 0, world.TilesWide, world.TilesHigh);
        var next = action switch
        {
            SelectionAction.Invert => SelectionRegion.Rectangle(bounds).Combine(current, SelectionCombine.Subtract),
            SelectionAction.Grow => current.Inflate(Adjustment, bounds),
            SelectionAction.Shrink => current.Inflate(-Adjustment, bounds),
            SelectionAction.Border => current.Combine(current.Inflate(-1, bounds), SelectionCombine.Subtract),
            SelectionAction.FromMask when !doc.MaskSettings.AllMasksOff =>
                current.Combine(SelectionRegion.FromPredicate(bounds, (x, y) => doc.MaskSettings.Passes(world.Tiles[x, y])), Combine),
            _ => null
        };
        if (next == null) return;
        doc.Selection.SetRegion(next);
        doc.UndoManager.RecordSelectionChange(doc.Selection, before, TimeSpan.Zero, EditorText.Get($"SelectionAction_{action}"));
    }
}

public sealed class SelectTool() : EditorTool(EditorText.Get("tool_selection_title"))
{
    private SelectionHistoryState _before;
    private SelectionRegion _basis = SelectionRegion.Empty;
    private SelectionRegion _stroke = SelectionRegion.Empty;
    private readonly List<Vector2Int32> _path = [];
    private Vector2Int32 _anchor;
    private SelectionShape _shape;
    private SelectionCombine _combine;
    private ToolModifiers _keys;

    protected override void OnTile(EditorSession doc, Vector2Int32 tile, bool left, bool right, bool start)
    {
        var options = doc.Tools.Selection;
        var world = doc.World;
        var bounds = new RectangleInt32(0, 0, world.TilesWide, world.TilesHigh);
        if (start)
        {
            _before = SelectionHistoryState.Capture(doc.Selection);
            _basis = doc.Selection.Region;
            _stroke = SelectionRegion.Empty;
            _path.Clear();
            _shape = options.Shape;
            // A polygon spans multiple presses. Keep the first vertex's mode until close or cancel.
            _combine = options.EffectiveCombine(Modifiers);
            if (left && options.CanCombine) options.GestureCombine = _combine;
            _keys = Modifiers;
            _anchor = tile;
        }

        if (_shape == SelectionShape.Polygon)
        {
            if (!start) return;
            var points = options.Vertices;
            if (!right && !(points.Count >= 3 && tile == points[0]))
            {
                options.AddVertex(tile);
                return;
            }
            if (points.Count >= 3) Commit(SelectionRegion.Polygon(points, bounds));
            options.CancelPolygon();
            return;
        }
        if (right)
        {
            doc.Selection.IsActive = false;
            return;
        }

        switch (_shape)
        {
            case SelectionShape.Move:
                if (_basis.Count == 0) return;
                var area = _basis.Bounds;
                int dx = Math.Clamp(tile.X - _anchor.X, -area.Left, bounds.Right - area.Right);
                int dy = Math.Clamp(tile.Y - _anchor.Y, -area.Top, bounds.Bottom - area.Bottom);
                doc.Selection.SetRegion(_basis.Translate(dx, dy, bounds));
                return;
            case SelectionShape.Wand:
                if (!start) return;
                var sample = world.Tiles[tile.X, tile.Y];
                Commit(SelectionRegion.Wand(bounds, tile, (x, y) =>
                    Matches(sample, world.Tiles[x, y], options.Match), options.Contiguous));
                return;
            case SelectionShape.Brush:
                var last = _path.Count == 0 ? tile : _path[^1];
                if (!start && last == tile) return;
                _path.Add(tile);
                _stroke = _stroke.Combine(SelectionRegion.Stroke([last, tile],
                    Math.Clamp(options.Radius, 0, 100), bounds), SelectionCombine.Add);
                Commit(_stroke);
                return;
            case SelectionShape.Lasso:
                if (_path.Count != 0 && _path[^1] == tile) return;
                _path.Add(tile);
                Commit(_path.Count < 3 ? SelectionRegion.Stroke(_path, 0, bounds) :
                    SelectionRegion.Polygon(_path, bounds));
                return;
        }

        // Match the corner shortcuts exactly so temporary modes never resize or constrain the box.
        bool adjust = _shape == SelectionShape.Rectangle && _combine == SelectionCombine.Replace &&
            _before.IsActive && _before.Shape == null;
        if (adjust && _keys == ToolModifiers.Control)
        {
            _anchor = new(_before.Area.Right - 1, _before.Area.Bottom - 1);
            tile = new(Math.Min(tile.X, _anchor.X), Math.Min(tile.Y, _anchor.Y));
        }
        else if (adjust && _keys == (ToolModifiers.Control | ToolModifiers.Shift | ToolModifiers.Alt))
        {
            _anchor = new(_before.Area.Left, _before.Area.Top);
            tile = new(Math.Max(tile.X, _anchor.X), Math.Max(tile.Y, _anchor.Y));
        }
        else if (Modifiers == ToolModifiers.Control)
        {
            int x = tile.X - _anchor.X, y = tile.Y - _anchor.Y;
            int side = Math.Max(Math.Abs(x), Math.Abs(y));
            tile = new(Math.Clamp(_anchor.X + Math.Sign(x) * side, 0, bounds.Right - 1),
                Math.Clamp(_anchor.Y + Math.Sign(y) * side, 0, bounds.Bottom - 1));
        }
        var box = new RectangleInt32(Math.Min(tile.X, _anchor.X), Math.Min(tile.Y, _anchor.Y),
            Math.Abs(tile.X - _anchor.X) + 1, Math.Abs(tile.Y - _anchor.Y) + 1);
        Commit(_shape == SelectionShape.Ellipse ? SelectionRegion.Ellipse(box) : SelectionRegion.Rectangle(box));

        void Commit(SelectionRegion candidate) => doc.Selection.SetRegion(_basis.Combine(candidate, _combine));
    }

    private static bool Matches(in Tile a, in Tile b, WandMatch match) => match switch
    {
        WandMatch.Tile => a.IsActive == b.IsActive && (!a.IsActive || a.Type == b.Type),
        WandMatch.Wall => a.Wall == b.Wall,
        WandMatch.TilePaint => a.IsActive == b.IsActive && (!a.IsActive || a.TileColor == b.TileColor),
        WandMatch.WallPaint => a.Wall == 0 ? b.Wall == 0 : b.Wall != 0 && a.WallColor == b.WallColor,
        WandMatch.Liquid => a.HasLiquid == b.HasLiquid && (!a.HasLiquid || a.LiquidType == b.LiquidType),
        _ => a == b
    };

    protected override void OnEnd(EditorSession doc)
    {
        if (doc.Tools.Selection.Path.Count == 0) doc.Tools.Selection.GestureCombine = null;
        string? label = null;
        if (doc.Selection.IsActive)
        {
            var shape = EditorText.Get(_shape == SelectionShape.Brush ? "tool_brush_title" : $"SelectionShape_{_shape}");
            label = _shape == SelectionShape.Move ? shape : $"{EditorText.Get($"SelectionCombine_{_combine}")} · {shape}";
        }
        doc.UndoManager.RecordSelectionChange(doc.Selection, _before, TimeSpan.Zero, label);
        _basis = _stroke = SelectionRegion.Empty;
        _before = default;
        _path.Clear();
    }
}
