using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.VisualTree;
using TEdit.Properties;
using TEdit5.Services;
using TEdit5.ViewModels.Tools;

namespace TEdit5.Views.Tools;

public partial class PasteStripView : UserControl
{
    public PasteStripView()
    {
        InitializeComponent();
        // MainWindow deliberately leaves keystrokes in text fields to their editor.
        AddHandler(KeyDownEvent, CoordinateKeyDown, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    private void CoordinateKeyDown(object? sender, KeyEventArgs args)
    {
        if (DataContext is not PasteViewModel paste || args.Source is not TextBox input ||
            input.FindAncestorOfType<NumericUpDown>() == null) return;
        switch (args.Key, args.KeyModifiers)
        {
            case (Key.Escape, KeyModifiers.None): paste.Cancel(); break;
            case (Key.Enter, KeyModifiers.None): Accept(this, args); break;
            case (Key.H, KeyModifiers.Control): paste.FlipH(); break;
            case (Key.H, KeyModifiers.Control | KeyModifiers.Shift): paste.FlipV(); break;
            case (Key.Q, KeyModifiers.Control): paste.RotateCW(); break;
            case (Key.Q, KeyModifiers.Control | KeyModifiers.Shift): paste.RotateCCW(); break;
            default: return;
        }
        args.Handled = true;
    }

    private async void Accept(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not PasteViewModel paste) return;
        try { await paste.AcceptAsync(); }
        catch (Exception ex) { await DialogService.MessageAsync(this, Language.common_error, ex.Message); }
    }
}
