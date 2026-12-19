using System;
using System.Linq;
using TEdit.Editor.Session;
using TEdit.Editor.Tools;
using TEdit.Editor.Undo;
using TEdit.Geometry;
using TEdit.Terraria;

namespace TEdit.Editor.Interaction;

[Flags]
public enum ToolModifiers { None = 0, Shift = 1, Control = 2, Alt = 4, Meta = 8 }

public readonly record struct ToolInput(Vector2Int32 Tile, bool Left, bool Right,
    ToolModifiers Modifiers = ToolModifiers.None);

public abstract class EditorTool(string label)
{
    protected string Label => label;
    protected EditorSession? Document { get; private set; }
    protected ToolModifiers Modifiers { get; private set; }

    public void Start(EditorSession session, ToolInput input)
    {
        if (!(input.Left || input.Right) || !session.World.ValidTileLocation(input.Tile)) return;
        if (Document != null) Finish();
        using var operation = session.EnterMutation();
        session.Tools.Select(this);
        Document = session;
        Modifiers = input.Modifiers;
        OnTile(session, input.Tile, input.Left, input.Right, true);
    }

    public void Drag(EditorSession session, ToolInput input)
    {
        if (!ReferenceEquals(Document, session)) return;
        if (!input.Left && !input.Right) { Finish(); return; }
        using var operation = session.EnterMutation();
        Modifiers = input.Modifiers;
        if (session.World.ValidTileLocation(input.Tile))
            OnTile(session, input.Tile, input.Left, input.Right, false);
    }

    public void Finish()
    {
        if (Document is not { } session) return;
        using var operation = session.EnterMutation();
        try { OnEnd(session); }
        finally { Document = null; }
    }

    protected virtual void OnEnd(EditorSession doc) { }
    protected abstract void OnTile(EditorSession doc, Vector2Int32 tile, bool left, bool right, bool start);
}

public sealed class SelectTool() : EditorTool(EditorText.Get("tool_selection_title"))
{
    private SelectionHistoryState _before;
    private Vector2Int32 _anchor;
    private bool _adjustStart;
    private bool _adjustEnd;

    protected override void OnTile(EditorSession doc, Vector2Int32 tile, bool left, bool right, bool start)
    {
        if (start)
        {
            _before = SelectionHistoryState.Capture(doc.Selection);
            _adjustStart = doc.Selection.IsActive && Modifiers.HasFlag(ToolModifiers.Control);
            _adjustEnd = doc.Selection.IsActive && Modifiers.HasFlag(ToolModifiers.Shift);
            var area = doc.Selection.SelectionArea;
            _anchor = _adjustStart ? new(area.Right - 1, area.Bottom - 1)
                : _adjustEnd ? new(area.Left, area.Top) : tile;
        }
        if (right)
        {
            doc.Selection.IsActive = false;
            return;
        }
        if (_adjustStart)
            tile = new(Math.Min(tile.X, _anchor.X), Math.Min(tile.Y, _anchor.Y));
        else if (_adjustEnd)
            tile = new(Math.Max(tile.X, _anchor.X), Math.Max(tile.Y, _anchor.Y));
        else if (Modifiers.HasFlag(ToolModifiers.Control))
        {
            int dx = tile.X - _anchor.X, dy = tile.Y - _anchor.Y;
            int side = Math.Max(Math.Abs(dx), Math.Abs(dy));
            tile = new(Math.Clamp(_anchor.X + Math.Sign(dx) * side, 0, doc.World.TilesWide - 1),
                Math.Clamp(_anchor.Y + Math.Sign(dy) * side, 0, doc.World.TilesHigh - 1));
        }
        doc.Selection.SetRectangle(_anchor, tile);
    }

    protected override void OnEnd(EditorSession doc) =>
        doc.UndoManager.RecordSelectionChange(doc.Selection, _before, TimeSpan.Zero);
}

public abstract class StrokeTool(string label) : EditorTool(label)
{
    private Vector2Int32 _last;
    private Vector2Int32 _anchor;
    private int? _direction;
    private bool _routed;
    private bool _line;
    private Vector2Int32? _lineEndpoint;
    private Vector2Int32 _lineStart;

    public void ResetLine() => _lineEndpoint = null;

    protected override void OnTile(EditorSession doc, Vector2Int32 tile, bool left, bool right, bool start)
    {
        if (start)
        {
            _routed = doc.Tools.IsRouting;
            _line = !_routed && left && Modifiers.HasFlag(ToolModifiers.Shift);
            _lineStart = _line ? _lineEndpoint ?? tile : tile;
            _lineEndpoint = null;
            _anchor = tile;
            _direction = null;
            doc.TilePicker.PlatformStairDirection = 0;
            doc.WorldEditor.BeginOperation();
            _last = tile;
        }
        if (_routed)
        {
            if (start) Route(doc, tile, right);
            return;
        }
        if (!left) return;
        if (!start && _line != Modifiers.HasFlag(ToolModifiers.Shift))
        {
            // A modifier can change during capture. Finish the previous segment
            // before starting a straight line or resuming freehand drawing.
            if (_line) Apply(doc.WorldEditor, _lineStart, _last);
            _line = !_line;
            _lineStart = _last;
        }
        if (!Modifiers.HasFlag(ToolModifiers.Control))
        {
            _direction = null;
            doc.TilePicker.PlatformStairDirection = 0;
        }
        if (Modifiers.HasFlag(ToolModifiers.Control))
        {
            int dx = Math.Abs(_anchor.X - tile.X), dy = Math.Abs(_anchor.Y - tile.Y);
            if (dx > 1 || dy > 1) _direction ??= ConstrainHelper.DetectDirection(dx, dy);
            tile = ConstrainHelper.Snap(tile, _anchor, _direction ?? ConstrainHelper.Horizontal);
            if (this is PencilTool && doc.TilePicker.PaintMode == PaintMode.Platform)
                doc.TilePicker.PlatformStairDirection = _direction == ConstrainHelper.Diagonal && tile.Y < _anchor.Y
                    ? Math.Sign(tile.X - _anchor.X) : 0;
        }
        if (!_line) Apply(doc.WorldEditor, _last, tile);
        _last = tile;
    }

    private void Route(EditorSession doc, Vector2Int32 tile, bool cancel)
    {
        var tools = doc.Tools;
        if (cancel) { tools.CancelRoute(); return; }
        var editor = doc.WorldEditor;
        if (tools.RouteAnchor == null)
        {
            tools.RouteAnchor = tile;
            editor.FillSolid([tile]);
            return;
        }

        var path = tools.CalculateRoute(tile);
        editor.FillSolid(path);
        if (this is PencilTool && doc.TilePicker.PaintMode == PaintMode.Platform && tools.IsWireMode45 && !doc.TilePicker.IsEraser)
            editor.ApplyPlatformStairFrames(path);
        tools.RouteAnchor = tools.WireChainMode ? tile : null;
    }

    protected abstract void Apply(WorldEditor editor, Vector2Int32 from, Vector2Int32 to);
    protected override void OnEnd(EditorSession doc)
    {
        if (_line)
        {
            Apply(doc.WorldEditor, _lineStart, _last);
            if (Math.Abs(_last.X - _anchor.X) <= 2 && Math.Abs(_last.Y - _anchor.Y) <= 2)
                _lineEndpoint = _last;
            _line = false;
        }
        doc.UndoManager.SaveUndo(Label);
        doc.TilePicker.PlatformStairDirection = 0;
    }
}

public sealed class PencilTool() : StrokeTool(EditorText.Get("tool_pencil_title"))
{
    protected override void Apply(WorldEditor editor, Vector2Int32 from, Vector2Int32 to)
    {
        bool thin = editor.TilePicker.PaintMode == PaintMode.Track ||
            (editor.TilePicker.PaintMode == PaintMode.Platform && editor.TilePicker.PlatformStairDirection != 0);
        editor.FillSolid((thin ? Shape.DrawLineThin(from, to) : Shape.DrawLineTool(from, to)).ToList());
    }
}

public sealed class PointTool() : EditorTool(EditorText.Get("tool_point_title"))
{
    protected override void OnTile(EditorSession doc, Vector2Int32 tile, bool left, bool right, bool start)
    {
        if (!left || !start || doc.Tools.PointName is not { } name) return;
        if (doc.World.MovePoint(name, tile)) doc.MarkModified();
    }
}

public sealed class PickerTool() : EditorTool(EditorText.Get("tool_picker_title"))
{
    protected override void OnTile(EditorSession doc, Vector2Int32 tile, bool left, bool right, bool start)
    {
        var sample = doc.World.Tiles[tile.X, tile.Y];
        if (right) doc.MaskSettings.SampleMask(sample);
        else if (doc.TilePicker.SampleTile(sample))
        {
            var catalog = doc.Sprites;
            var sheet = catalog.AllSheets.FirstOrDefault(s => s.Tile == sample.Type);
            if (sheet != null) catalog.Pick(sheet.GetStyleFromUV(new(sample.U, sample.V)) ?? sheet.Default);
        }
    }
}
