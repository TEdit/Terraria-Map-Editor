using System;
using Avalonia;
using Avalonia.Input;
using Avalonia.Rendering.SceneGraph;
using TEdit.Editor;
using TEdit.Editor.Interaction;
using Core = TEdit.Editor.Interaction;
using TEdit.Geometry;
using TEdit.Properties;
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
public abstract partial class DocumentTool(string name, string tooltip, EditorTool? tool = null) : ReactiveObject, IMouseTool
{
    public string Name => name;
    public string Tooltip => tooltip;
    [Reactive] private bool _isActive;
    internal DocumentViewModel? Document { get; set; }
    private bool _pressed;
    private int _historyStart;
    private PaletteEntry? _stroke;
    internal bool IsPressed => _pressed;
    internal EditorTool? Tool => tool;
    private KeyModifiers _modifiers;

    private ToolInput Input(Point point, bool left, bool right) =>
        new(new((int)point.X, (int)point.Y), left, right, ToToolModifiers(_modifiers));

    internal static ToolModifiers ToToolModifiers(KeyModifiers modifiers)
    {
        ToolModifiers keys = ToolModifiers.None;
        if (modifiers.HasFlag(KeyModifiers.Shift)) keys |= ToolModifiers.Shift;
        if (modifiers.HasFlag(KeyModifiers.Control)) keys |= ToolModifiers.Control;
        if (modifiers.HasFlag(KeyModifiers.Alt)) keys |= ToolModifiers.Alt;
        if (modifiers.HasFlag(KeyModifiers.Meta)) keys |= ToolModifiers.Meta;
        return keys;
    }

    public void Press(WorldEditor editor, PointerPoint buttons, Point point, KeyModifiers modifiers = KeyModifiers.None) =>
        Start(editor, point, buttons.Properties.IsLeftButtonPressed, buttons.Properties.IsRightButtonPressed, modifiers);

    internal void Start(WorldEditor editor, Point point, bool left, bool right, KeyModifiers modifiers = KeyModifiers.None)
    {
        if (Document is not { Operation: null, Paste: null } doc || !IsActive || editor != doc.WorldEditor ||
            !(left || right)) return;
        if ((point.X < 0 || point.Y < 0 || !doc.World.ValidTileLocation((int)point.X, (int)point.Y)) &&
            !(this is ShapeTool && doc.ToolSelection.Drawing.Active)) return;
        if (left && modifiers.HasFlag(KeyModifiers.Alt) && this is PencilTool or AreaTool)
        {
            doc.ToolSelection.TraceWire(new((int)point.X, (int)point.Y));
            return;
        }
        if (!_pressed && this is BrushTool or PencilTool or FillTool)
        {
            _historyStart = doc.UndoManager.CurrentIndex;
            _stroke = doc.ToolSelection.Library.Current();
        }
        _pressed = true;
        _modifiers = modifiers;
        if (Tool is Core.PointTool) doc.Session.Tools.PointName = doc.ToolSelection.SelectedPoint?.Name;
        Tool?.Start(doc.Session, Input(point, left, right));
        OnPress(doc, point, right);
    }

    public void Move(WorldEditor editor, PointerPoint buttons, Point point, KeyModifiers modifiers = KeyModifiers.None) =>
        Drag(editor, point, buttons.Properties.IsLeftButtonPressed, buttons.Properties.IsRightButtonPressed, modifiers);

    internal void Drag(WorldEditor editor, Point point, bool left, bool right, KeyModifiers? modifiers = null)
    {
        if (!_pressed || Document is not { Operation: null } doc || editor != doc.WorldEditor) return;
        if (!left && !right) { Finish(); return; }
        if (modifiers.HasValue) _modifiers = modifiers.Value;
        if (left) OnDrag(doc, point, _modifiers);
        if (point.X >= 0 && point.Y >= 0 && doc.World.ValidTileLocation((int)point.X, (int)point.Y))
            Tool?.Drag(doc.Session, Input(point, left, right));
    }

    public void Release(WorldEditor editor, PointerPoint buttons, Point point, KeyModifiers modifiers = KeyModifiers.None)
    {
        if (editor == Document?.WorldEditor && !buttons.Properties.IsLeftButtonPressed &&
            !buttons.Properties.IsRightButtonPressed) Finish(editor, point);
    }

    public void LeaveWindow(WorldEditor editor, PointerPoint buttons, Point point)
    {
        if (editor == Document?.WorldEditor) Finish();
    }

    // Capture loss or switching tools ends a stroke without a release target.
    internal void Finish(WorldEditor? releasedEditor = null, Point point = default)
    {
        if (!_pressed) return;
        _pressed = false;
        Tool?.Finish();
        if (Document is not { } doc) return;
        if (_stroke != null && doc.UndoManager.CurrentIndex > _historyStart)
            doc.ToolSelection.Library.RecordEdit(_stroke);
        _stroke = null;
        if (releasedEditor == doc.WorldEditor && IsActive && doc.Operation == null && doc.Paste == null &&
            point.X >= 0 && point.Y >= 0 && doc.World.ValidTileLocation((int)point.X, (int)point.Y))
            OnRelease(doc, new((int)point.X, (int)point.Y));
    }

    protected virtual void OnRelease(DocumentViewModel doc, Vector2Int32 tile) { }
    protected virtual void OnPress(DocumentViewModel doc, Point point, bool right) { }
    protected virtual void OnDrag(DocumentViewModel doc, Point point, KeyModifiers modifiers) { }
}

public sealed class PasteTool() : DocumentTool("Paste", Language.tool_paste_title);

public sealed class ArrowTool() : DocumentTool("Arrow", Language.tool_arrow_title)
{
    private bool _inspect;

    protected override void OnPress(DocumentViewModel doc, Point point, bool right) => _inspect = right;

    protected override void OnRelease(DocumentViewModel doc, Vector2Int32 tile)
    {
        if (!_inspect) return;
        if (doc.Inspection.TrySelectAt(doc.World, tile.X, tile.Y)) doc.OpenPanel(SidebarTab.SpecialTiles);
        else doc.ToolSelection.TraceWire(tile);
    }
}

public abstract class StrokeTool(string name, string tooltip, Core.StrokeTool tool)
    : DocumentTool(name, tooltip, tool)
{
    internal void ResetLine() => ((Core.StrokeTool)Tool!).ResetLine();
}

public abstract class AreaTool(string name, string tooltip, Core.AreaTool tool) : StrokeTool(name, tooltip, tool);

public sealed class SelectTool() : DocumentTool("Selection", Language.tool_selection_title, new Core.SelectTool());
public sealed class PencilTool() : StrokeTool("Pencil", Language.tool_pencil_title, new Core.PencilTool());
public sealed class PointTool() : DocumentTool("Point", Language.tool_point_title, new Core.PointTool());
public sealed class PickerTool() : DocumentTool("Picker", Language.tool_picker_title, new Core.PickerTool());
public sealed class FillTool() : DocumentTool("Fill", Language.tool_fill_title, new Core.FillTool());
public sealed class BrushTool() : AreaTool("Brush", Language.tool_brush_title, new Core.BrushTool());
public sealed class HammerTool() : AreaTool("Hammer", Language.tool_hammer_title, new Core.HammerTool());
public sealed class MorphTool() : AreaTool("Morph", Language.tool_morph_title, new Core.MorphTool());
public sealed class SpriteTool() : StrokeTool("Sprite2", Language.tool_sprite2_title, new Core.SpriteTool());
