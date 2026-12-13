using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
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
        var summary = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var top = new StackPanel { Spacing = 4, Margin = new Thickness(0, 0, 0, 6), Children = { title, summary } };
        SetDock(top, Dock.Top);
        Children.Add(top);

        // Position zero is a navigation target, never an edit or a saved checkpoint.
        var open = new UndoHistoryEntry(0, Language.menu_file_open, TimeSpan.Zero);
        var newestFirst = new ObservableCollection<UndoHistoryEntry> { open };
        var list = new ListBox
        {
            ItemsSource = newestFirst, Background = Brushes.Transparent,
            // Dropping the redo branch can briefly leave a recycled item without an entry.
            ItemTemplate = new FuncDataTemplate<UndoHistoryEntry>((entry, _) =>
                entry is null ? null : HistoryRow(document, entry))
        };
        list.Styles.Add(new Style(selector => selector.OfType<ListBoxItem>())
        {
            Setters =
            {
                new Setter(ListBoxItem.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch),
                new Setter(ListBoxItem.PaddingProperty, new Thickness(0))
            }
        });
        AutomationProperties.SetName(list, Language.history_title);
        Children.Add(list);

        void UpdateSummary(object? sender, PropertyChangedEventArgs? args)
        {
            open.State = undo.CurrentIndex == 0 ? UndoHistoryState.Current : UndoHistoryState.Applied;
            summary.Text = !undo.HasHistory ? Language.history_empty :
                string.Format(Language.history_undo_count, undo.CurrentIndex) + "    " +
                string.Format(Language.history_redo_count, undo.RedoCount);
        }

        var history = (INotifyCollectionChanged)undo.History;
        void Rebuild()
        {
            newestFirst.Clear();
            foreach (var entry in undo.History.Reverse()) newestFirst.Add(entry);
            newestFirst.Add(open);
        }
        void HistoryChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            // UndoManager appends edits and drops the redo tail when branching.
            if (e.Action == NotifyCollectionChangedAction.Add && e.NewStartingIndex == undo.History.Count - 1 &&
                e.NewItems is { Count: 1 } added)
                newestFirst.Insert(0, (UndoHistoryEntry)added[0]!);
            else if (e.Action == NotifyCollectionChangedAction.Remove && e.OldStartingIndex == undo.History.Count &&
                e.OldItems is { Count: 1 })
                newestFirst.RemoveAt(0);
            else Rebuild();
        }
        AttachedToVisualTree += (_, _) =>
        {
            Rebuild();
            UpdateSummary(null, null);
            undo.PropertyChanged += UpdateSummary;
            history.CollectionChanged += HistoryChanged;
        };
        DetachedFromVisualTree += (_, _) =>
        {
            undo.PropertyChanged -= UpdateSummary;
            history.CollectionChanged -= HistoryChanged;
        };
    }

    private static Button HistoryRow(DocumentViewModel document, UndoHistoryEntry entry)
    {
        var number = new TextBlock { Text = entry.Position.ToString(), Opacity = .7, MinWidth = 24 };
        var label = new TextBlock { Text = entry.Label, TextTrimming = TextTrimming.CharacterEllipsis };
        var elapsed = new TextBlock { Text = entry.ElapsedText, Opacity = .7, IsVisible = entry.Position > 0 };
        var status = new TextBlock();
        Grid.SetColumn(label, 1);
        Grid.SetColumn(elapsed, 2);
        Grid.SetColumn(status, 3);
        var row = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(5, 3),
            Content = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), ColumnSpacing = 5,
                Children = { number, label, elapsed, status }
            }
        };
        AutomationProperties.SetName(row, entry.Label);
        ToolTip.SetTip(row, entry.Position == 0 ? Language.history_start : entry.Label);
        void Update(object? sender, PropertyChangedEventArgs? args)
        {
            status.Text = entry.State switch
            {
                UndoHistoryState.Current => Language.history_current,
                UndoHistoryState.Undone => Language.history_undone,
                _ => string.Empty
            };
            status.IsVisible = entry.State != UndoHistoryState.Applied;
            label.FontWeight = entry.State == UndoHistoryState.Current ? FontWeight.SemiBold : FontWeight.Normal;
            label.Opacity = status.Opacity = entry.State == UndoHistoryState.Undone ? .65 : 1;
            if (entry.State == UndoHistoryState.Current) row.Background = Brushes.DimGray;
            else row.ClearValue(Button.BackgroundProperty);
        }
        row.Click += (_, _) => document.NavigateHistory(entry.Position);
        row.AttachedToVisualTree += (_, _) => { entry.PropertyChanged += Update; Update(null, null); };
        row.DetachedFromVisualTree += (_, _) => entry.PropertyChanged -= Update;
        return row;
    }
}
