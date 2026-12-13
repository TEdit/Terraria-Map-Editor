using System;
using System.Collections.Generic;
using Avalonia.Input;
using TEdit5.Services;

namespace TEdit5.ViewModels.Tools;

/// <summary>Translate configured editor gestures into the logical buttons consumed by DocumentTool.</summary>
internal sealed class EditorPointerBindings
{
    private readonly List<(ShortcutGesture Gesture, string Id)> _bindings = [];

    public void Reload(EditorPreferences preferences)
    {
        _bindings.Clear();
        foreach (var action in ShortcutBindings.Definitions)
            if (action.IsEditorGesture)
                foreach (var binding in ShortcutBindings.GetBindings(preferences, action.Id))
                    _bindings.Add((binding, action.Id));
    }

    internal static bool Applicable(string id, string tool) => id switch
    {
        "selection.adjust.startpoint" or "selection.adjust.endpoint" => tool == "Selection",
        "editor.draw.constrain" or "editor.draw.line" => tool != "Selection",
        "editor.wire.trace" => tool is "Brush" or "Pencil" or "Morph" or "Hammer",
        _ => true
    };

    internal static KeyModifiers LogicalModifiers(string id) => id switch
    {
        "selection.adjust.startpoint" or "editor.draw.constrain" => KeyModifiers.Control,
        "selection.adjust.endpoint" or "editor.draw.line" => KeyModifiers.Shift,
        "editor.wire.trace" => KeyModifiers.Alt,
        _ => KeyModifiers.None
    };

    private string? ResolveButton(ShortcutPointer pointer, KeyModifiers modifiers, string tool)
    {
        string? fallback = null;
        foreach (var (gesture, id) in _bindings)
        {
            if (gesture.Pointer != pointer || !Applicable(id, tool)) continue;
            if (gesture.Modifiers == modifiers) return id;
            // Modified clicks have precedence over normal drawing. Unassigned
            // combinations still work as ordinary clicks without injecting a modifier.
            if (gesture.Modifiers == KeyModifiers.None && id is "editor.draw" or "editor.secondary" or "editor.pan")
                fallback = id;
        }
        return fallback;
    }

    internal (bool Left, bool Right, bool Pan, KeyModifiers Modifiers) Resolve(PointerPointProperties properties,
        KeyModifiers modifiers, string tool)
    {
        bool left = false, right = false, pan = false;
        KeyModifiers logical = KeyModifiers.None;
        void Read(ShortcutPointer pointer)
        {
            var id = ResolveButton(pointer, modifiers, tool);
            switch (id)
            {
                case null: return;
                case "editor.pan": pan = true; return;
                case "editor.secondary": right = true; return;
                default:
                    left = true;
                    logical |= LogicalModifiers(id);
                    return;
            }
        }

        if (properties.IsLeftButtonPressed) Read(ShortcutPointer.LeftClick);
        if (properties.IsRightButtonPressed) Read(ShortcutPointer.RightClick);
        if (properties.IsMiddleButtonPressed) Read(ShortcutPointer.MiddleClick);
        if (properties.IsXButton1Pressed) Read(ShortcutPointer.Mouse4);
        if (properties.IsXButton2Pressed) Read(ShortcutPointer.Mouse5);
        return (left, right, pan, logical);
    }
}
