using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TEdit5.Views.Tools;

namespace TEdit5.Views.Inspect;

// Keep the committed preview visible while the user browses a filtered list.
// Only a click on a row or Enter changes the slot draft.
internal sealed class SlotPicker<T> : Button where T : notnull
{
    protected override Type StyleKeyOverride => typeof(Button);
    private readonly ContentControl _preview = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox _search = MaterialPicker.CreateSearchBox();
    private readonly ListBox _results = new() { MaxHeight = 300, Padding = new Thickness(0, 0, 12, 0) };
    private readonly Func<string, IEnumerable<T>> _choices;
    private readonly Func<T, bool> _selected;
    public event Action<T>? Chosen;

    public SlotPicker(string prompt, Func<string, IEnumerable<T>> choices, Func<T, bool> selected,
        Func<T, Control> row)
    {
        _choices = choices;
        _selected = selected;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        Padding = new Thickness(3, 1);
        Content = InspectPanelFactory.Row("*,Auto", _preview, EditorIcons.Create("ChevronDown20", 11));
        AutomationProperties.SetName(this, prompt);
        _search.PlaceholderText = prompt;
        _results.ItemTemplate = new FuncDataTemplate<T>((value, _) => value == null ? null : row(value));
        ScrollViewer.SetHorizontalScrollBarVisibility(_results, ScrollBarVisibility.Disabled);
        ScrollViewer.SetIsScrollChainingEnabled(_results, false);
        DockPanel.SetDock(_search, Dock.Top);
        var content = new DockPanel { Width = 310, VerticalSpacing = 4, Children = { _search, _results } };
        var popup = new Flyout { Content = content, Placement = PlacementMode.BottomEdgeAlignedLeft };
        Flyout = popup;
        popup.Opened += (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is { } host)
                _results.MaxHeight = Math.Clamp(host.ClientSize.Height - 100, 120, 300);
            _search.Clear();
            RefreshChoices();
            Dispatcher.UIThread.Post(() =>
            {
                if (popup.IsOpen) _search.Focus();
            }, DispatcherPriority.Input);
        };
        popup.Closed += (_, _) => _results.ItemsSource = null;
        _search.TextChanged += (_, _) => RefreshChoices();
        void Commit()
        {
            if (_results.SelectedItem is not T choice) return;
            popup.Hide();
            Chosen?.Invoke(choice);
        }
        _results.Tapped += (_, e) =>
        {
            if (e.Source is Control source && source.FindAncestorOfType<ListBoxItem>(includeSelf: true) != null) Commit();
        };
        content.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (_search.IsKeyboardFocusWithin && e.Key is Key.Up or Key.Down && _results.ItemCount > 0)
                _results.SelectedIndex = Math.Clamp(_results.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, _results.ItemCount - 1);
            else if (e.Key == Key.Enter)
            {
                if (_results.SelectedIndex < 0 && _results.ItemCount > 0) _results.SelectedIndex = 0;
                Commit();
            }
            else if (e.Key == Key.Escape) popup.Hide();
            else return;
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
    }

    public void Display(Control preview, string caption)
    {
        _preview.Content = preview;
        ToolTip.SetTip(this, caption);
    }

    public void RefreshChoices()
    {
        if (Flyout?.IsOpen != true) return;
        var term = _search.Text?.Trim() ?? "";
        var choices = _choices(term).ToArray();
        _results.ItemsSource = choices;
        _results.SelectedIndex = term.Length == 0 ? Array.FindIndex(choices, choice => _selected(choice)) : -1;
    }
}
