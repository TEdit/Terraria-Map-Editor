using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using TEdit5.ViewModels.Tools;

namespace TEdit5.Views.Tools;

public partial class InputCaptureWindow : Window
{
    public InputCaptureWindow()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, Capture, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, CapturePointer, RoutingStrategies.Tunnel);
        AddHandler(PointerWheelChangedEvent, CaptureWheel, RoutingStrategies.Tunnel);
    }

    private void CapturePointer(object? sender, PointerPressedEventArgs args)
    {
        if (args.Source is Button || (args.Source as Visual)?.FindAncestorOfType<Button>() != null) return;
        if (ShortcutGesture.FromPointer(args.GetCurrentPoint(this), args.KeyModifiers) is not { } gesture) return;
        args.Handled = true;
        Close(gesture);
    }

    private void CaptureWheel(object? sender, PointerWheelEventArgs args)
    {
        if (ShortcutGesture.FromWheel(args.Delta.Y, args.KeyModifiers) is not { } gesture) return;
        args.Handled = true;
        Close(gesture);
    }

    private void Capture(object? sender, KeyEventArgs args)
    {
        args.Handled = true;
        if (args.Key == Key.Escape && args.KeyModifiers == KeyModifiers.None)
        {
            Close();
            return;
        }
        var gesture = new KeyGesture(args.Key, args.KeyModifiers);
        if (ShortcutBindings.IsValid(gesture)) Close(new ShortcutGesture(gesture));
    }

    private void Cancel(object? sender, RoutedEventArgs args) => Close();
}
