using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using TEdit.Editor.Interaction;
using TEdit.Editor.Undo;
using TEdit5.Editor;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Tools;

namespace TEdit5.Views;

public partial class MainWindow
{
    private readonly List<(ShortcutGesture Gesture, string Id, Func<Task> Run, Func<bool> Enabled)> _keys = [];
    private readonly EditorPointerBindings _pointerBindings = new();
    private readonly SelectionCursors _selectionCursors = new();
    private KeyModifiers _cursorModifiers;
    private ShortcutGesture? _panHold, _pickerHold;
    private string? _previousTool;
    private long _pickerStarted;

    public bool IsPanHeld => _panHold != null;

    public (bool Left, bool Right, bool Pan, KeyModifiers Modifiers) ResolvePointer(PointerPoint point, KeyModifiers modifiers) =>
        _pointerBindings.Resolve(point.Properties, modifiers, Model.ToolSelection.ActiveToolName);

    private void InitializeInput()
    {
        // Scoped to the world host so rebinding clicks never steals settings,
        // menus, toolbars, text input, or scrolling in a side panel.
        GameHost.AddHandler(PointerPressedEvent, ShortcutPressed, RoutingStrategies.Tunnel);
        GameHost.AddHandler(PointerWheelChangedEvent, ShortcutWheel, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, ShortcutReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyUpEvent, ShortcutKeyUp, RoutingStrategies.Tunnel, handledEventsToo: true);
        GameHost.PointerEntered += TrackCursor;
        GameHost.AddHandler(PointerMovedEvent, TrackCursor, RoutingStrategies.Tunnel, handledEventsToo: true);
        GameHost.AddHandler(PointerPressedEvent, TrackCursor, RoutingStrategies.Tunnel, handledEventsToo: true);
        GameHost.AddHandler(PointerReleasedEvent, TrackCursor, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyDownEvent, (_, e) => SetCursorModifiers(e.KeyModifiers), RoutingStrategies.Tunnel, handledEventsToo: true);
        Deactivated += (_, _) =>
        {
            EndHolds();
            _cursorModifiers = KeyModifiers.None;
            RefreshSelectionCursor();
        };
        Closed += (_, _) =>
        {
            GameHost.Cursor = null;
            _selectionCursors.Dispose();
        };
    }

    private void TrackCursor(object? sender, PointerEventArgs e) => SetCursorModifiers(e.KeyModifiers);

    private void SetCursorModifiers(KeyModifiers modifiers)
    {
        if (_cursorModifiers == modifiers) return;
        _cursorModifiers = modifiers;
        RefreshSelectionCursor();
    }

    private void SelectionCursorChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ToolSelectionViewModel.ActiveTool) or nameof(SelectionOptions.Shape)
            or nameof(SelectionOptions.Combine) or nameof(SelectionOptions.GestureCombine))
            RefreshSelectionCursor();
    }

    private void RefreshSelectionCursor()
    {
        if (DataContext is not MainWindowViewModel { CanEdit: true, SelectedDocument.Paste: null } model ||
            !model.ToolSelection.ShowSelection || IsPanHeld)
        {
            GameHost.Cursor = null;
            return;
        }
        var options = model.ToolSelection.Settings.Selection;
        var keys = DocumentTool.ToToolModifiers(_pointerBindings.SelectionModifiers(_cursorModifiers));
        GameHost.Cursor = options.CanCombine ? _selectionCursors.For(options.EffectiveCombine(keys)) : _selectionCursors.Move;
    }

    private void RefreshShortcuts()
    {
        EndHolds();
        _keys.Clear();
        _pointerBindings.Reload(Model.Preferences);
        Model.ToolSelection.RefreshToolTips(Model.Preferences);
        RefreshSelectionCursor();
        void Register(string id, Action run, Func<bool> enabled)
        {
            foreach (var gesture in ShortcutBindings.GetBindings(Model.Preferences, id))
                _keys.Add((gesture, id, () => { run(); return Task.CompletedTask; }, enabled));
        }

        // Selection takes precedence over scrolling only while the selection tool
        // has an active rectangle. These pairs deliberately have identical defaults.
        bool CanAdjust() => Model.CanEdit && _current is { Paste: null, Selection.IsActive: true }
            && Model.ToolSelection.ActiveToolName == "Selection";
        foreach (var (name, x, y) in new[] { ("up", 0, -1), ("down", 0, 1), ("left", -1, 0), ("right", 1, 0) })
        foreach (var fast in new[] { false, true })
        {
            var suffix = name + (fast ? ".fast" : "");
            var step = fast ? 5 : 1;
            Register("selection.move." + suffix, () => AdjustSelection(_current!, x * step, y * step, false), CanAdjust);
            Register("selection.resize." + suffix, () => AdjustSelection(_current!, x * step, y * step, true), CanAdjust);
        }

        foreach (var bind in _shortcutBindings) bind();
        Register("nav.reset", () => Model.ToolSelection.Deselect(),
            () => Model.CanEdit && _current is { Selection.IsActive: true, Paste: null });
        Register("nav.pan", () => { }, () => Model.CanEdit);
        foreach (var gesture in ShortcutBindings.GetBindings(Model.Preferences, "file.reload"))
            _keys.Add((gesture, "file.reload", () => OpenPathAsync(_current!.FilePath!),
                () => Model.CanEdit && _current?.FilePath is { Length: > 0 }));

        foreach (var definition in ShortcutBindings.Definitions)
        {
            if (!definition.IsEditorGesture) continue;
            var id = definition.Id;
            foreach (var gesture in ShortcutBindings.GetBindings(Model.Preferences, id))
            {
                // Mouse buttons go through the viewport, which also owns pointer capture
                // for continuous strokes. A key or wheel tick performs a single edit.
                if (gesture.Pointer is not (ShortcutPointer.None or ShortcutPointer.WheelUp or ShortcutPointer.WheelDown)) continue;
                _keys.Add((gesture, id, () => { RunEditorGesture(id); return Task.CompletedTask; },
                    () => Model.CanEdit && _current?.Paste == null && GameHost.IsPointerOver
                        && EditorPointerBindings.Applicable(id, Model.ToolSelection.ActiveToolName)));
            }
        }
    }

    internal static void AdjustSelection(DocumentViewModel doc, int dx, int dy, bool resize)
    {
        if (doc.Operation != null || doc.Paste != null || !doc.Selection.IsActive) return;
        using var operation = doc.Session.EnterMutation();
        var before = SelectionHistoryState.Capture(doc.Selection);
        var area = doc.Selection.SelectionArea;
        if (resize)
        {
            area.Width = Math.Max(1, Math.Min(area.Width + dx, doc.World.TilesWide - area.X));
            area.Height = Math.Max(1, Math.Min(area.Height + dy, doc.World.TilesHigh - area.Y));
        }
        else
        {
            area.X = Math.Max(0, Math.Min(area.X + dx, doc.World.TilesWide - area.Width));
            area.Y = Math.Max(0, Math.Min(area.Y + dy, doc.World.TilesHigh - area.Height));
        }
        if (before.Shape is { } shape)
            doc.Selection.SetRegion(resize ? shape.Resize(area) :
                shape.Translate(area.X - before.Area.X, area.Y - before.Area.Y, area));
        else doc.Selection.SelectionArea = area;
        doc.UndoManager.RecordSelectionChange(doc.Selection, before, TimeSpan.Zero);
    }

    private void RunEditorGesture(string id)
    {
        if (id == "editor.pan" || _current is not { } doc || Model.ToolSelection.ActiveTool is not DocumentTool tool) return;
        ExecuteEditorGesture(tool, doc, id);
    }

    internal static void ExecuteEditorGesture(DocumentTool tool, DocumentViewModel doc, string id)
    {
        bool secondary = id == "editor.secondary";
        var target = doc.CursorTileCoordinate;
        try
        {
            tool.Start(doc.WorldEditor, target, !secondary, secondary, EditorPointerBindings.LogicalModifiers(id));
        }
        finally { tool.Finish(doc.WorldEditor, target); }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || DataContext is not MainWindowViewModel { IsIdle: true } || e.Source is TextBox ||
            (e.Source as Visual)?.FindAncestorOfType<TextBox>() != null) return;
        if (_current is { Operation: null, Paste: null } doc && Model.ToolSelection is { ShowShape: true, Drawing.Active: true } tools &&
            e.KeyModifiers == KeyModifiers.None && e.Key is Key.Enter or Key.Escape)
        {
            if (e.Key == Key.Enter) tools.Drawing.Apply(doc);
            else tools.Drawing.Cancel();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && Model.ToolSelection.Settings.Selection.Path.Count > 0)
        {
            Model.ToolSelection.Settings.Selection.CancelPolygon();
            e.Handled = true;
            return;
        }
        foreach (var (gesture, id, run, enabled) in _keys)
        {
            if (!gesture.Matches(e) || !enabled()) continue;
            e.Handled = true;
            DispatchShortcut(gesture, id, run);
            return;
        }
    }

    private void ShortcutPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Handled || DataContext is not MainWindowViewModel { CanEdit: true }) return;
        var input = ShortcutGesture.FromPointer(e.GetCurrentPoint(GameHost), e.KeyModifiers);
        if (input == null) return;
        foreach (var (gesture, id, run, enabled) in _keys)
        {
            if (gesture != input || !enabled()) continue;
            e.Handled = true;
            DispatchShortcut(gesture, id, run);
            return;
        }
    }

    private void ShortcutWheel(object? sender, PointerWheelEventArgs e)
    {
        if (e.Handled || DataContext is not MainWindowViewModel { CanEdit: true }) return;
        var input = ShortcutGesture.FromWheel(e.Delta.Y, e.KeyModifiers);
        if (input == null) return;
        foreach (var (gesture, id, run, enabled) in _keys)
        {
            if (gesture != input || !enabled()) continue;
            if (DefaultZoom(id, e.Delta.Y)) return;
            e.Handled = true;
            _ = RunAsync(run);
            return;
        }
        // When a direction is unbound, also suppress the renderer's default.
        // Keep Shift+wheel recentering if the unmodified binding still zooms.
        e.Handled = !_keys.Exists(entry => entry.Gesture.Pointer == input.Pointer
            && entry.Gesture.Modifiers == KeyModifiers.None && DefaultZoom(entry.Id, e.Delta.Y));
    }

    private static bool DefaultZoom(string id, double delta) =>
        id == (delta > 0 ? "nav.zoom.in" : "nav.zoom.out");

    private void DispatchShortcut(ShortcutGesture gesture, string id, Func<Task> run)
    {
        switch (id)
        {
            case "nav.pan" or "editor.pan":
                _panHold ??= gesture;
                RefreshSelectionCursor();
                return;
            case "tool.picker":
                if (_pickerHold != null) return; // Ignore OS key repeats.
                _pickerHold = gesture;
                _pickerStarted = Stopwatch.GetTimestamp();
                _previousTool = Model.ToolSelection.ActiveTool?.Name;
                break;
        }
        _ = RunAsync(run);
    }

    private void ShortcutKeyUp(object? sender, KeyEventArgs e)
    {
        SetCursorModifiers(e.KeyModifiers);
        if (_panHold?.Keyboard?.Key == e.Key)
        {
            _panHold = null;
            RefreshSelectionCursor();
        }
        if (_pickerHold?.Keyboard?.Key == e.Key) EndPicker();
    }

    private void ShortcutReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_panHold == null && _pickerHold == null) return;
        if (ShortcutGesture.FromPointer(e.GetCurrentPoint(this), e.KeyModifiers) is not { } gesture) return;
        if (_panHold?.Pointer == gesture.Pointer)
        {
            _panHold = null;
            RefreshSelectionCursor();
        }
        if (_pickerHold?.Pointer == gesture.Pointer) EndPicker();
    }

    private void EndHolds()
    {
        _panHold = null;
        if (_pickerHold != null) EndPicker();
    }

    private void EndPicker()
    {
        _pickerHold = null;
        if (DataContext is MainWindowViewModel { CanEdit: true } model &&
            model.ToolSelection.ActiveTool?.Name == "Picker" && _previousTool is not (null or "Picker")
            && Stopwatch.GetElapsedTime(_pickerStarted).TotalMilliseconds > model.Preferences.PickerHoldThresholdMs)
            model.ToolSelection.SelectTool(_previousTool);
        _previousTool = null;
    }
}
