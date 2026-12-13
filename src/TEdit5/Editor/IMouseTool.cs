using System;
using System.Linq;
using Avalonia;
using Avalonia.Input;
using Avalonia.Rendering.SceneGraph;
using TEdit.Editor;
using TEdit.Editor.Tools;
using TEdit.Editor.Undo;
using TEdit.Geometry;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit.ViewModel;
using TEdit5.ViewModels;

namespace TEdit5.Editor;

public interface IMouseTool
{
    ICustomDrawOperation? DrawTool => null;
    string Name { get; }
    string Tooltip { get; }
    bool IsActive { get; set; }
    void Move(WorldEditor editor, PointerPoint buttons, Point worldCoordinate, KeyModifiers modifiers = KeyModifiers.None) { }
    void Press(WorldEditor editor, PointerPoint buttons, Point worldCoordinate, KeyModifiers modifiers = KeyModifiers.None) { }
    void Release(WorldEditor editor, PointerPoint buttons, Point worldCoordinate, KeyModifiers modifiers = KeyModifiers.None) { }
    void LeaveWindow(WorldEditor editor, PointerPoint buttons, Point worldCoordinate) { }
    void Scroll(int delta, Point worldCoordinate) { }
}

// The viewport supplies tile coordinates. Reject stale events after a world or tool switch.
public abstract partial class DocumentTool(string name, string tooltip) : ReactiveObject, IMouseTool
{
    public string Name => name;
    public string Tooltip => tooltip;
    [Reactive] private bool _isActive;
    internal DocumentViewModel? Document { get; set; }
    private bool _pressed;
    protected KeyModifiers Modifiers { get; private set; }

    public void Press(WorldEditor editor, PointerPoint buttons, Point point, KeyModifiers modifiers = KeyModifiers.None) =>
        Start(editor, point, buttons.Properties.IsLeftButtonPressed, buttons.Properties.IsRightButtonPressed, modifiers);

    internal void Start(WorldEditor editor, Point point, bool left, bool right, KeyModifiers modifiers = KeyModifiers.None)
    {
        if (Document is not { Operation: null, Paste: null } doc || !IsActive || editor != doc.WorldEditor ||
            !(left || right) || point.X < 0 || point.Y < 0 || !doc.World.ValidTileLocation((int)point.X, (int)point.Y)) return;
        if (left && modifiers.HasFlag(KeyModifiers.Alt) && this is PencilTool or AreaTool)
        {
            doc.ToolSelection.TraceWire(new((int)point.X, (int)point.Y));
            return;
        }
        _pressed = true;
        Modifiers = modifiers;
        OnTile(doc, new((int)point.X, (int)point.Y), left, right, true);
    }

    public void Move(WorldEditor editor, PointerPoint buttons, Point point, KeyModifiers modifiers = KeyModifiers.None) =>
        Drag(editor, point, buttons.Properties.IsLeftButtonPressed, buttons.Properties.IsRightButtonPressed, modifiers);

    internal void Drag(WorldEditor editor, Point point, bool left, bool right, KeyModifiers? modifiers = null)
    {
        if (!_pressed || Document is not { Operation: null } doc || editor != doc.WorldEditor) return;
        if (!left && !right) { Finish(); return; }
        if (modifiers.HasValue) Modifiers = modifiers.Value;
        if (point.X >= 0 && point.Y >= 0 && doc.World.ValidTileLocation((int)point.X, (int)point.Y))
            OnTile(doc, new((int)point.X, (int)point.Y), left, right, false);
    }

    public void Release(WorldEditor editor, PointerPoint buttons, Point point, KeyModifiers modifiers = KeyModifiers.None)
    {
        if (!buttons.Properties.IsLeftButtonPressed && !buttons.Properties.IsRightButtonPressed) Finish(editor, point);
    }

    public void LeaveWindow(WorldEditor editor, PointerPoint buttons, Point point) => Finish();

    // Capture loss or switching tools ends a stroke without a release target.
    internal void Finish(WorldEditor? releasedEditor = null, Point point = default)
    {
        if (!_pressed) return;
        _pressed = false;
        if (Document is not { } doc) return;
        OnEnd(doc);
        if (releasedEditor == doc.WorldEditor && IsActive && doc.Operation == null && doc.Paste == null &&
            point.X >= 0 && point.Y >= 0 && doc.World.ValidTileLocation((int)point.X, (int)point.Y))
            OnRelease(doc, new((int)point.X, (int)point.Y));
    }

    protected virtual void OnRelease(DocumentViewModel doc, Vector2Int32 tile) { }
    protected virtual void OnEnd(DocumentViewModel doc) { }
    protected virtual void OnTile(DocumentViewModel doc, Vector2Int32 tile, bool left, bool right, bool start) { }
}

public sealed class PasteTool() : DocumentTool("Paste", Language.tool_paste_title);

public sealed class ArrowTool() : DocumentTool("Arrow", Language.tool_arrow_title)
{
    private bool _inspect;

    protected override void OnTile(DocumentViewModel doc, Vector2Int32 tile, bool left, bool right, bool start)
    {
        if (start) _inspect = right;
    }

    protected override void OnRelease(DocumentViewModel doc, Vector2Int32 tile)
    {
        if (!_inspect) return;
        if (doc.Inspection.TrySelectAt(doc.World, tile.X, tile.Y)) doc.OpenPanel(SidebarTab.SpecialTiles);
        else doc.ToolSelection.TraceWire(tile);
    }
}

public sealed class SelectTool() : DocumentTool("Selection", Language.tool_selection_title)
{
    private SelectionHistoryState _before;
    private Vector2Int32 _anchor;
    private bool _adjustStart;
    private bool _adjustEnd;

    protected override void OnTile(DocumentViewModel doc, Vector2Int32 tile, bool left, bool right, bool start)
    {
        if (start)
        {
            _before = SelectionHistoryState.Capture(doc.Selection);
            _adjustStart = doc.Selection.IsActive && Modifiers.HasFlag(KeyModifiers.Control);
            _adjustEnd = doc.Selection.IsActive && Modifiers.HasFlag(KeyModifiers.Shift);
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
        else if (Modifiers.HasFlag(KeyModifiers.Control))
        {
            int dx = tile.X - _anchor.X, dy = tile.Y - _anchor.Y;
            int side = Math.Max(Math.Abs(dx), Math.Abs(dy));
            tile = new(Math.Clamp(_anchor.X + Math.Sign(dx) * side, 0, doc.World.TilesWide - 1),
                Math.Clamp(_anchor.Y + Math.Sign(dy) * side, 0, doc.World.TilesHigh - 1));
        }
        doc.Selection.SetRectangle(_anchor, tile);
    }

    protected override void OnEnd(DocumentViewModel doc) =>
        doc.UndoManager.RecordSelectionChange(doc.Selection, _before, TimeSpan.Zero);
}

public abstract class StrokeTool(string name, string label) : DocumentTool(name, label)
{
    private Vector2Int32 _last;
    private Vector2Int32 _anchor;
    private int? _direction;
    private bool _routed;
    private bool _line;
    private Vector2Int32? _lineEndpoint;
    private Vector2Int32 _lineStart;

    internal void ResetLine() => _lineEndpoint = null;

    protected override void OnTile(DocumentViewModel doc, Vector2Int32 tile, bool left, bool right, bool start)
    {
        if (start)
        {
            _routed = doc.ToolSelection.IsRouting;
            _line = !_routed && left && Modifiers.HasFlag(KeyModifiers.Shift);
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
        if (!start && _line != Modifiers.HasFlag(KeyModifiers.Shift))
        {
            // A modifier can change during capture. Finish the previous segment
            // before starting a straight line or resuming freehand drawing.
            if (_line) Apply(doc.WorldEditor, _lineStart, _last);
            _line = !_line;
            _lineStart = _last;
        }
        if (!Modifiers.HasFlag(KeyModifiers.Control))
        {
            _direction = null;
            doc.TilePicker.PlatformStairDirection = 0;
        }
        if (Modifiers.HasFlag(KeyModifiers.Control))
        {
            int dx = Math.Abs(_anchor.X - tile.X), dy = Math.Abs(_anchor.Y - tile.Y);
            if (dx > 1 || dy > 1) _direction ??= ConstrainHelper.DetectDirection(dx, dy);
            tile = ConstrainHelper.Snap(tile, _anchor, _direction ?? ConstrainHelper.Horizontal);
            if (this is PencilTool && doc.ToolSelection.ShowPlatform)
                doc.TilePicker.PlatformStairDirection = _direction == ConstrainHelper.Diagonal && tile.Y < _anchor.Y
                    ? Math.Sign(tile.X - _anchor.X) : 0;
        }
        if (!_line) Apply(doc.WorldEditor, _last, tile);
        _last = tile;
    }

    private void Route(DocumentViewModel doc, Vector2Int32 tile, bool cancel)
    {
        var tools = doc.ToolSelection;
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
        if (this is PencilTool && tools.ShowPlatform && tools.IsWireMode45 && !tools.TilePicker.IsEraser)
            editor.ApplyPlatformStairFrames(path);
        tools.RouteAnchor = tools.WireChainMode ? tile : null;
    }

    protected abstract void Apply(WorldEditor editor, Vector2Int32 from, Vector2Int32 to);
    protected override void OnEnd(DocumentViewModel doc)
    {
        if (_line)
        {
            Apply(doc.WorldEditor, _lineStart, _last);
            if (Math.Abs(_last.X - _anchor.X) <= 2 && Math.Abs(_last.Y - _anchor.Y) <= 2)
                _lineEndpoint = _last;
            _line = false;
        }
        doc.UndoManager.SaveUndo(Tooltip);
        doc.TilePicker.PlatformStairDirection = 0;
    }
}

public sealed class PencilTool() : StrokeTool("Pencil", Language.tool_pencil_title)
{
    protected override void Apply(WorldEditor editor, Vector2Int32 from, Vector2Int32 to)
    {
        bool thin = editor.TilePicker.PaintMode == PaintMode.Track ||
            (editor.TilePicker.PaintMode == PaintMode.Platform && editor.TilePicker.PlatformStairDirection != 0);
        editor.FillSolid((thin ? Shape.DrawLineThin(from, to) : Shape.DrawLineTool(from, to)).ToList());
    }
}

public sealed class PointTool() : DocumentTool("Point", Language.tool_point_title)
{
    protected override void OnTile(DocumentViewModel doc, Vector2Int32 tile, bool left, bool right, bool start)
    {
        if (!left || !start || doc.ToolSelection.SelectedPoint?.Name is not { } name) return;
        if (doc.World.MovePoint(name, tile)) doc.MarkModified();
    }
}

public sealed class PickerTool() : DocumentTool("Picker", Language.tool_picker_title)
{
    protected override void OnTile(DocumentViewModel doc, Vector2Int32 tile, bool left, bool right, bool start)
    {
        var sample = doc.World.Tiles[tile.X, tile.Y];
        if (right) doc.ToolSelection.MaskSettings.SampleMask(sample);
        else if (doc.TilePicker.SampleTile(sample))
        {
            var browser = doc.Inspection.GetSprites(doc);
            var sheet = browser.AllSheets.FirstOrDefault(s => s.Tile == sample.Type);
            if (sheet != null) browser.Pick(sheet.GetStyleFromUV(new(sample.U, sample.V)) ?? sheet.Default);
        }
    }
}
