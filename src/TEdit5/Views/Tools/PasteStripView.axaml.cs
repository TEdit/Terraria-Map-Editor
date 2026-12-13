using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.VisualTree;
using TEdit.Properties;
using TEdit5.Services;
using TEdit5.ViewModels;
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
        var preferences = (TopLevel.GetTopLevel(this)?.DataContext as MainWindowViewModel)?.Preferences;
        switch (CoordinateAction(preferences ?? new EditorPreferences(), args))
        {
            case "nav.reset": paste.Cancel(); break;
            case "paste.accept": Accept(this, args); break;
            case "paste.flip.h": paste.FlipH(); break;
            case "paste.flip.v": paste.FlipV(); break;
            case "paste.rotate.cw": paste.RotateCW(); break;
            case "paste.rotate.ccw": paste.RotateCCW(); break;
            default: return;
        }
        args.Handled = true;
    }

    internal static string? CoordinateAction(EditorPreferences preferences, KeyEventArgs args) =>
        ShortcutBindings.Definitions.FirstOrDefault(action =>
            (action.Id == "nav.reset" || action.Id.StartsWith("paste.", StringComparison.Ordinal))
            && ShortcutBindings.GetGestures(preferences, action.Id).Any(key => key.Matches(args)))?.Id;

    private async void Accept(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not PasteViewModel paste) return;
        try { await paste.AcceptAsync(); }
        catch (Exception ex) { await DialogService.MessageAsync(this, Language.common_error, ex.Message); }
    }
}
