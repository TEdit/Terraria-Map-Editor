using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia.Input;

namespace TEdit5.ViewModels.Tools;

// WPF's InputBinding names double as the persisted (culture-independent) gesture syntax.
public enum ShortcutPointer { None, LeftClick, RightClick, MiddleClick, Mouse4, Mouse5, WheelUp, WheelDown }

public sealed record ShortcutGesture
{
    public KeyGesture? Keyboard { get; }
    public ShortcutPointer Pointer { get; }
    public KeyModifiers Modifiers { get; }

    public ShortcutGesture(KeyGesture keyboard)
    {
        Keyboard = keyboard;
        Modifiers = keyboard.KeyModifiers;
    }

    public ShortcutGesture(ShortcutPointer pointer, KeyModifiers modifiers = KeyModifiers.None)
    {
        if (pointer == ShortcutPointer.None || !Enum.IsDefined(pointer)) throw new ArgumentOutOfRangeException(nameof(pointer));
        Pointer = pointer;
        Modifiers = modifiers;
    }

    public static implicit operator ShortcutGesture(KeyGesture keyboard) => new(keyboard);

    public bool Matches(KeyEventArgs args) => Keyboard?.Matches(args) == true;

    internal bool IsValid => Keyboard == null || ShortcutBindings.IsValid(Keyboard);

    public static ShortcutGesture? FromWheel(double deltaY, KeyModifiers modifiers) =>
        deltaY == 0 ? null : new(deltaY > 0 ? ShortcutPointer.WheelUp : ShortcutPointer.WheelDown, modifiers);

    public static ShortcutGesture? FromPointer(PointerPoint point, KeyModifiers modifiers) =>
        point.Properties.PointerUpdateKind switch
        {
            PointerUpdateKind.LeftButtonPressed or PointerUpdateKind.LeftButtonReleased => new(ShortcutPointer.LeftClick, modifiers),
            PointerUpdateKind.RightButtonPressed or PointerUpdateKind.RightButtonReleased => new(ShortcutPointer.RightClick, modifiers),
            PointerUpdateKind.MiddleButtonPressed or PointerUpdateKind.MiddleButtonReleased => new(ShortcutPointer.MiddleClick, modifiers),
            PointerUpdateKind.XButton1Pressed or PointerUpdateKind.XButton1Released => new(ShortcutPointer.Mouse4, modifiers),
            PointerUpdateKind.XButton2Pressed or PointerUpdateKind.XButton2Released => new(ShortcutPointer.Mouse5, modifiers),
            _ => null
        };

    public static ShortcutGesture Parse(string text)
    {
        var separator = text.LastIndexOf('+');
        var input = text[(separator + 1)..].Trim();
        if (!Enum.TryParse<ShortcutPointer>(input, true, out var pointer) || pointer == ShortcutPointer.None
            || !string.Equals(input, pointer.ToString(), StringComparison.OrdinalIgnoreCase))
            return new(KeyGesture.Parse(text));

        // Keep the same modifier aliases and validation as Avalonia keyboard gestures.
        var modifiers = separator < 0 ? KeyModifiers.None : KeyGesture.Parse(text[..(separator + 1)] + nameof(Key.F1)).KeyModifiers;
        return new(pointer, modifiers);
    }

    internal string Serialize() => Keyboard?.ToString("g", CultureInfo.InvariantCulture) ?? ToString();

    public override string ToString()
    {
        if (Keyboard != null) return Keyboard.ToString();
        var parts = new List<string>(5);
        if (Modifiers.HasFlag(KeyModifiers.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(KeyModifiers.Shift)) parts.Add(nameof(KeyModifiers.Shift));
        if (Modifiers.HasFlag(KeyModifiers.Alt)) parts.Add(nameof(KeyModifiers.Alt));
        if (Modifiers.HasFlag(KeyModifiers.Meta)) parts.Add(nameof(KeyModifiers.Meta));
        parts.Add(Pointer.ToString());
        return string.Join('+', parts);
    }
}
