using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using TEdit.Editor.Undo;
using TEdit.Properties;
using TEdit5.ViewModels;

namespace TEdit5.Views;

internal sealed class HistoryPanel : DockPanel
{
    public HistoryPanel(DocumentViewModel document)
    {
        Margin = new Thickness(8);
        var undo = document.UndoManager;
        var title = new TextBlock { Text = Language.history_title, Classes = { "heading" } };
        var summary = new TextBlock();
        var start = new Button { Content = Language.history_start, HorizontalAlignment = HorizontalAlignment.Stretch };
        start.Click += (_, _) => document.NavigateHistory(0);
        var top = new StackPanel { Spacing = 4, Margin = new Thickness(0, 0, 0, 6), Children = { title, summary, start } };
        SetDock(top, Dock.Top);
        Children.Add(top);
        var list = new ListBox
        {
            ItemsSource = undo.History, Background = Avalonia.Media.Brushes.Transparent,
            ItemTemplate = new FuncDataTemplate<UndoHistoryEntry>((entry, _) =>
            {
                var row = new Button { HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(5, 3) };
                var label = new TextBlock { TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis };
                row.Content = label;
                void Update()
                {
                    var state = entry.State switch
                    {
                        UndoHistoryState.Current => Language.history_current,
                        UndoHistoryState.Undone => Language.history_undone,
                        _ => string.Empty
                    };
                    label.Text = $"{entry.Position}   {entry.Label}   {entry.ElapsedText}   {state}";
                    ToolTip.SetTip(row, label.Text);
                }
                row.Click += (_, _) => document.NavigateHistory(entry.Position);
                void Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => Update();
                row.AttachedToVisualTree += (_, _) => { entry.PropertyChanged += Changed; Update(); };
                row.DetachedFromVisualTree += (_, _) => entry.PropertyChanged -= Changed;
                return row;
            })
        };
        Children.Add(list);
        void UpdateSummary()
        {
            start.IsVisible = undo.HasHistory;
            start.IsEnabled = undo.CurrentIndex > 0;
            summary.Text = !undo.HasHistory ? Language.history_empty :
                string.Format(Language.history_undo_count, undo.CurrentIndex) + "    " +
                string.Format(Language.history_redo_count, undo.RedoCount);
        }
        undo.PropertyChanged += (_, _) => UpdateSummary();
        UpdateSummary();
    }
}
