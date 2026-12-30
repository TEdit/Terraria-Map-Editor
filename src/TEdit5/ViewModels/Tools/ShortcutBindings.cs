using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Avalonia.Input;
using TEdit.Properties;
using TEdit5.Services;

namespace TEdit5.ViewModels.Tools;

internal sealed record ShortcutDefinition(string Id, string NameKey, string CategoryKey, string[] Defaults)
{
    public bool Editable => true;
    internal bool IsSelectionMode => Id is "selection.replace" or "selection.add" or "selection.subtract"
        or "selection.intersect" or "selection.xor";
    internal bool IsEditorGesture => IsSelectionMode || Id is "selection.adjust.startpoint" or "selection.adjust.endpoint"
        or "editor.wire.trace" or "editor.draw" or "editor.secondary" or "editor.draw.constrain" or "editor.draw.line" or "editor.pan";

    public string Label => Language.ResourceManager.GetString(NameKey, Language.Culture)!;
    public string Description => Id is "selection.adjust.startpoint" or "selection.adjust.endpoint"
        ? Label : Language.ResourceManager.GetString(NameKey + "_desc", Language.Culture) ?? string.Empty;
    public string Category => Language.ResourceManager.GetString(CategoryKey, Language.Culture)!;
}

/// <summary>Input defaults from WPF InputService, indexed by command ID rather than translated menu text.</summary>
public static class ShortcutBindings
{
    internal static readonly ShortcutDefinition[] Definitions =
    [
        // Editing
        new("edit.copy", nameof(Language.input_edit_copy), nameof(Language.input_category_editing), ["Ctrl+C"]),
        new("edit.cut", nameof(Language.input_edit_cut), nameof(Language.input_category_editing), ["Ctrl+X"]),
        new("edit.paste", nameof(Language.input_edit_paste), nameof(Language.input_category_editing), ["Ctrl+V"]),
        new("edit.undo", nameof(Language.input_edit_undo), nameof(Language.input_category_editing), ["Ctrl+Z"]),
        new("edit.redo", nameof(Language.input_edit_redo), nameof(Language.input_category_editing), ["Ctrl+Y"]),
        new("paste.accept", nameof(Language.input_paste_accept), nameof(Language.input_category_editing), ["Enter"]),
        new("paste.rotate.cw", nameof(Language.input_paste_rotate_cw), nameof(Language.input_category_editing), ["Ctrl+Q"]),
        new("paste.rotate.ccw", nameof(Language.input_paste_rotate_ccw), nameof(Language.input_category_editing), ["Ctrl+Shift+Q"]),
        new("paste.flip.h", nameof(Language.input_paste_flip_h), nameof(Language.input_category_editing), ["Ctrl+H"]),
        new("paste.flip.v", nameof(Language.input_paste_flip_v), nameof(Language.input_category_editing), ["Ctrl+Shift+H"]),
        new("edit.crop", nameof(Language.input_edit_crop), nameof(Language.input_category_editing), []),
        new("edit.expand", nameof(Language.input_edit_expand), nameof(Language.input_category_editing), []),
        // File
        new("file.new", nameof(Language.input_file_new), nameof(Language.input_category_file), ["Ctrl+N"]),
        new("file.open", nameof(Language.input_file_open), nameof(Language.input_category_file), ["Ctrl+O"]),
        new("file.save", nameof(Language.input_file_save), nameof(Language.input_category_file), ["Ctrl+S"]),
        new("file.saveas", nameof(Language.input_file_saveas), nameof(Language.input_category_file), ["Ctrl+Shift+S"]),
        new("file.saveasversion", nameof(Language.input_file_saveasversion), nameof(Language.input_category_file), ["Ctrl+Shift+Alt+S"]),
        new("file.reload", nameof(Language.input_file_reload), nameof(Language.input_category_file), ["F5"]),
        new("app.settings", nameof(Language.input_app_settings), nameof(Language.input_category_file), ["Ctrl+OemComma"]),
        // Help
        new("help.wiki", nameof(Language.input_help_wiki), nameof(Language.input_category_help), ["F1"]),
        // Navigation
        new("nav.scroll.up", nameof(Language.input_nav_scroll_up), nameof(Language.input_category_navigation), ["Up"]),
        new("nav.scroll.down", nameof(Language.input_nav_scroll_down), nameof(Language.input_category_navigation), ["Down"]),
        new("nav.scroll.left", nameof(Language.input_nav_scroll_left), nameof(Language.input_category_navigation), ["Left"]),
        new("nav.scroll.right", nameof(Language.input_nav_scroll_right), nameof(Language.input_category_navigation), ["Right"]),
        new("nav.scroll.up.fast", nameof(Language.input_nav_scroll_up_fast), nameof(Language.input_category_navigation), ["Shift+Up"]),
        new("nav.scroll.down.fast", nameof(Language.input_nav_scroll_down_fast), nameof(Language.input_category_navigation), ["Shift+Down"]),
        new("nav.scroll.left.fast", nameof(Language.input_nav_scroll_left_fast), nameof(Language.input_category_navigation), ["Shift+Left"]),
        new("nav.scroll.right.fast", nameof(Language.input_nav_scroll_right_fast), nameof(Language.input_category_navigation), ["Shift+Right"]),
        new("nav.pan", nameof(Language.input_nav_pan), nameof(Language.input_category_navigation), ["Space"]),
        new("nav.zoom.in", nameof(Language.input_nav_zoom_in), nameof(Language.input_category_navigation), ["Ctrl+OemPlus", "WheelUp"]),
        new("nav.zoom.out", nameof(Language.input_nav_zoom_out), nameof(Language.input_category_navigation), ["Ctrl+OemMinus", "WheelDown"]),
        new("nav.reset", nameof(Language.input_nav_reset), nameof(Language.input_category_navigation), ["Escape"]),
        // Selection
        new("selection.all", nameof(Language.input_selection_all), nameof(Language.input_category_selection), ["Ctrl+A"]),
        new("selection.none", nameof(Language.input_selection_none), nameof(Language.input_category_selection), ["Ctrl+D"]),
        new("selection.delete", nameof(Language.input_selection_delete), nameof(Language.input_category_selection), ["Delete"]),
        new("selection.move.up", nameof(Language.input_selection_move_up), nameof(Language.input_category_selection), ["Up"]),
        new("selection.move.down", nameof(Language.input_selection_move_down), nameof(Language.input_category_selection), ["Down"]),
        new("selection.move.left", nameof(Language.input_selection_move_left), nameof(Language.input_category_selection), ["Left"]),
        new("selection.move.right", nameof(Language.input_selection_move_right), nameof(Language.input_category_selection), ["Right"]),
        new("selection.move.up.fast", nameof(Language.input_selection_move_up_fast), nameof(Language.input_category_selection), ["Shift+Up"]),
        new("selection.move.down.fast", nameof(Language.input_selection_move_down_fast), nameof(Language.input_category_selection), ["Shift+Down"]),
        new("selection.move.left.fast", nameof(Language.input_selection_move_left_fast), nameof(Language.input_category_selection), ["Shift+Left"]),
        new("selection.move.right.fast", nameof(Language.input_selection_move_right_fast), nameof(Language.input_category_selection), ["Shift+Right"]),
        new("selection.resize.up", nameof(Language.input_selection_resize_up), nameof(Language.input_category_selection), ["Ctrl+Up"]),
        new("selection.resize.down", nameof(Language.input_selection_resize_down), nameof(Language.input_category_selection), ["Ctrl+Down"]),
        new("selection.resize.left", nameof(Language.input_selection_resize_left), nameof(Language.input_category_selection), ["Ctrl+Left"]),
        new("selection.resize.right", nameof(Language.input_selection_resize_right), nameof(Language.input_category_selection), ["Ctrl+Right"]),
        new("selection.resize.up.fast", nameof(Language.input_selection_resize_up_fast), nameof(Language.input_category_selection), ["Ctrl+Shift+Up"]),
        new("selection.resize.down.fast", nameof(Language.input_selection_resize_down_fast), nameof(Language.input_category_selection), ["Ctrl+Shift+Down"]),
        new("selection.resize.left.fast", nameof(Language.input_selection_resize_left_fast), nameof(Language.input_category_selection), ["Ctrl+Shift+Left"]),
        new("selection.resize.right.fast", nameof(Language.input_selection_resize_right_fast), nameof(Language.input_category_selection), ["Ctrl+Shift+Right"]),
        new("selection.adjust.startpoint", nameof(Language.input_selection_adjust_startpoint), nameof(Language.input_category_selection), ["Ctrl+LeftClick"]),
        new("selection.adjust.endpoint", nameof(Language.input_selection_adjust_endpoint), nameof(Language.input_category_selection), ["Ctrl+Shift+Alt+LeftClick"]),
        new("selection.replace", nameof(Language.SelectionCombine_Replace), nameof(Language.input_category_selection), ["Ctrl+Shift+LeftClick"]),
        new("selection.add", nameof(Language.SelectionCombine_Add), nameof(Language.input_category_selection), ["Shift+LeftClick"]),
        new("selection.subtract", nameof(Language.SelectionCombine_Subtract), nameof(Language.input_category_selection), ["Alt+LeftClick"]),
        new("selection.intersect", nameof(Language.SelectionCombine_Intersect), nameof(Language.input_category_selection), ["Shift+Alt+LeftClick"]),
        new("selection.xor", nameof(Language.SelectionCombine_Xor), nameof(Language.input_category_selection), ["Ctrl+Alt+LeftClick"]),
        // Toggles
        new("toggle.eraser", nameof(Language.input_toggle_eraser), nameof(Language.input_category_toggles), ["Z"]),
        new("toggle.swap", nameof(Language.input_toggle_swap), nameof(Language.input_category_toggles), ["X"]),
        new("toggle.tile", nameof(Language.input_toggle_tile), nameof(Language.input_category_toggles), ["Q"]),
        new("toggle.wall", nameof(Language.input_toggle_wall), nameof(Language.input_category_toggles), ["W"]),
        // ToolDrawing
        new("editor.wire.modecycle", nameof(Language.input_editor_wire_modecycle), nameof(Language.input_category_tooldrawing), ["Shift+W"]),
        new("editor.wire.togglehv", nameof(Language.input_editor_wire_togglehv), nameof(Language.input_category_tooldrawing), ["Shift+Q"]),
        new("editor.wire.color1", nameof(Language.input_editor_wire_color1), nameof(Language.input_category_tooldrawing), ["D1"]),
        new("editor.wire.color2", nameof(Language.input_editor_wire_color2), nameof(Language.input_category_tooldrawing), ["D2"]),
        new("editor.wire.color3", nameof(Language.input_editor_wire_color3), nameof(Language.input_category_tooldrawing), ["D3"]),
        new("editor.wire.color4", nameof(Language.input_editor_wire_color4), nameof(Language.input_category_tooldrawing), ["D4"]),
        new("editor.wire.trace", nameof(Language.input_editor_wire_trace), nameof(Language.input_category_tooldrawing), ["Alt+LeftClick"]),
        new("editor.draw", nameof(Language.input_editor_draw), nameof(Language.input_category_tooldrawing), ["LeftClick"]),
        new("editor.secondary", nameof(Language.input_editor_secondary), nameof(Language.input_category_tooldrawing), ["RightClick"]),
        new("editor.draw.constrain", nameof(Language.input_editor_draw_constrain), nameof(Language.input_category_tooldrawing), ["Ctrl+LeftClick"]),
        new("editor.draw.line", nameof(Language.input_editor_draw_line), nameof(Language.input_category_tooldrawing), ["Shift+LeftClick"]),
        new("editor.pan", nameof(Language.input_editor_pan), nameof(Language.input_category_tooldrawing), ["MiddleClick"]),
        // Tools
        new("tool.arrow", nameof(Language.input_tool_arrow), nameof(Language.input_category_tools), ["A"]),
        new("tool.brush", nameof(Language.input_tool_brush), nameof(Language.input_category_tools), ["B"]),
        new("tool.shape", nameof(Language.tool_brush_shape_label), nameof(Language.input_category_tools), []),
        new("tool.pencil", nameof(Language.input_tool_pencil), nameof(Language.input_category_tools), ["E"]),
        new("tool.fill", nameof(Language.input_tool_fill), nameof(Language.input_category_tools), ["F"]),
        new("tool.picker", nameof(Language.input_tool_picker), nameof(Language.input_category_tools), ["R"]),
        new("tool.point", nameof(Language.input_tool_point), nameof(Language.input_category_tools), ["P"]),
        new("tool.selection", nameof(Language.input_tool_selection), nameof(Language.input_category_tools), ["S"]),
        new("tool.sprite", nameof(Language.input_tool_sprite), nameof(Language.input_category_tools), ["T"]),
        new("tool.hammer", nameof(Language.input_tool_hammer), nameof(Language.input_category_tools), ["H"]),
        new("tool.morph", nameof(Language.input_tool_morph), nameof(Language.input_category_tools), ["M"]),
    ];

    private static readonly Dictionary<string, ShortcutDefinition> ById = Definitions.ToDictionary(item => item.Id);

    public static KeyGesture? GetGesture(EditorPreferences preferences, string actionId) =>
        GetGestures(preferences, actionId).FirstOrDefault();

    public static IReadOnlyList<KeyGesture> GetGestures(EditorPreferences preferences, string actionId) =>
        GetBindings(preferences, actionId).Select(gesture => gesture.Keyboard).OfType<KeyGesture>().ToArray();

    public static IReadOnlyList<ShortcutGesture> GetBindings(EditorPreferences preferences, string actionId)
    {
        if (!ById.TryGetValue(actionId, out var definition)) return [];
        if (SavedBindings(preferences, actionId) is { } bindings) return bindings;
        var defaults = definition.Defaults.Select(ShortcutGesture.Parse);
        // Existing profiles may already use a new selection shortcut. Filter here so the
        // router, cursor, settings and tooltip all agree, regardless of definition order.
        if (definition.IsSelectionMode || actionId == "selection.adjust.endpoint")
            defaults = defaults.Where(key => !preferences.Shortcuts.Keys.Any(id =>
                ById.ContainsKey(id) && EditorPointerBindings.Applicable(id, "Selection") &&
                SavedBindings(preferences, id)?.Contains(key) == true));
        return defaults.ToArray();
    }

    private static ShortcutGesture[]? SavedBindings(EditorPreferences preferences, string actionId)
    {
        if (preferences.Shortcuts.TryGetValue(actionId, out var saved) && saved != null)
        {
            // An empty override unbinds the action. A malformed preference must not break startup.
            try
            {
                var keys = saved.Where(text => !string.IsNullOrWhiteSpace(text))
                    .Select(ShortcutGesture.Parse).Where(gesture => gesture.IsValid).Distinct().ToArray();
                if (saved.Length == 0 || keys.Length > 0) return keys;
            }
            catch (Exception error) when (error is FormatException or ArgumentException or OverflowException) { }
        }
        return null;
    }

    internal static bool IsValid(KeyGesture gesture) => Enum.IsDefined(gesture.Key) && gesture.Key is not
        (Key.None or Key.System or Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
            or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin);
}

/// <summary>Changes stay local to the settings window until Save.</summary>
public sealed class ShortcutDraft
{
    private readonly Dictionary<string, ObservableCollection<ShortcutGesture>> _keys;
    public ShortcutDraft(EditorPreferences preferences)
    {
        _keys = ShortcutBindings.Definitions.ToDictionary(item => item.Id,
            item => new ObservableCollection<ShortcutGesture>(ShortcutBindings.GetBindings(preferences, item.Id)));
    }

    internal ObservableCollection<ShortcutGesture> Keys(string id) => _keys[id];

    internal string? Add(ShortcutDefinition target, ShortcutGesture gesture)
    {
        if (!gesture.IsValid || _keys[target.Id].Contains(gesture)) return null;
        if (Conflict(target, gesture) is { } message) return message;
        _keys[target.Id].Add(gesture);
        return null;
    }

    internal void Remove(ShortcutDefinition target, ShortcutGesture gesture)
    {
        _keys[target.Id].Remove(gesture);
    }

    internal string? Reset(ShortcutDefinition target)
    {
        var defaults = target.Defaults.Select(ShortcutGesture.Parse).ToArray();
        foreach (var key in defaults)
            if (Conflict(target, key) is { } message) return message;
        _keys[target.Id].Clear();
        foreach (var key in defaults) _keys[target.Id].Add(key);
        return null;
    }

    private string? Conflict(ShortcutDefinition target, ShortcutGesture gesture)
    {
        var existing = ShortcutBindings.Definitions.FirstOrDefault(other =>
            other.Id != target.Id && !SharedDefault(other, target, gesture)
            && _keys[other.Id].Contains(gesture));
        return existing == null ? null : string.Format(
            Language.ResourceManager.GetString("keybind_conflict", Language.Culture)!, gesture, existing.Label);
    }

    // WPF shares arrows between a live selection and scrolling, and modified clicks
    // between selection gestures and drawing. Restoring either default must stay possible.
    private static bool SharedDefault(ShortcutDefinition first, ShortcutDefinition second, ShortcutGesture gesture) =>
        first.Defaults.Any(value => ShortcutGesture.Parse(value) == gesture)
        && second.Defaults.Any(value => ShortcutGesture.Parse(value) == gesture);

    internal void Apply(EditorPreferences preferences)
    {
        var updated = new Dictionary<string, string[]>(preferences.Shortcuts);
        foreach (var action in ShortcutBindings.Definitions)
        {
            var keys = _keys[action.Id];
            if (keys.SequenceEqual(action.Defaults.Select(ShortcutGesture.Parse))) updated.Remove(action.Id);
            else updated[action.Id] = keys.Select(key => key.Serialize()).ToArray();
        }
        preferences.Shortcuts = updated;
    }
}
