using TEdit.Editor.Edits;
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using TEdit.Properties;
using TEdit5.ViewModels;

namespace TEdit5.Views;

public sealed class UVEditorWindow : Window
{
    public UVEditorWindow(DocumentViewModel document, TEdit.Editor.Session.EditorOperation operation)
    {
        Title = Language.menu_uveditor_title;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Width = 390;
        Height = 620;
        MinWidth = 340;
        MinHeight = 500;
        var edit = new FrameEdit(document.Session);
        var rows = edit.GetRows();
        var list = new ListBox { ItemsSource = rows };
        void Preview() => list.ItemTemplate = new FuncDataTemplate<int>((index, _) =>
            new TextBlock { Text = edit.Preview(index).ToString() });
        Preview();

        static NumericUpDown Number(int value) => new()
        {
            Minimum = short.MinValue, Maximum = short.MaxValue, Value = value,
            Width = 60, ShowButtonSpinner = false, FormatString = "0"
        };
        static short Read(NumericUpDown input) => (short)(input.Value ?? 0);
        static Button ActionButton(string label, Action action)
        {
            var button = new Button { Content = label, MinWidth = 78, Height = 30,
                HorizontalContentAlignment = HorizontalAlignment.Center };
            button.Click += (_, _) => action();
            return button;
        }
        static WrapPanel Pair(string title, NumericUpDown u, NumericUpDown v)
        {
            var pair = new WrapPanel { Orientation = Orientation.Horizontal };
            pair.Children.Add(new TextBlock { Text = title, Classes = { "heading" }, VerticalAlignment = VerticalAlignment.Center });
            foreach (var (key, field) in new[] { ("frame_coordinate_u", u), ("frame_coordinate_v", v) })
            {
                pair.Children.Add(new TextBlock { Text = Language.ResourceManager.GetString(key, Language.Culture),
                    Margin = new Thickness(10, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center });
                pair.Children.Add(field);
            }
            return pair;
        }
        var stepU = Number(18);
        var stepV = Number(18);
        var manualU = Number(0);
        var manualV = Number(0);
        var pad = new Grid { ColumnDefinitions = new("32,32,32"), RowDefinitions = new("32,32,32"),
            HorizontalAlignment = HorizontalAlignment.Center };
        void Direction(int x, int y, int degrees)
        {
            var icon = EditorIcons.Create("ArrowUp20", 14);
            icon.RenderTransform = new RotateTransform(degrees);
            var button = new Button { Content = icon, Width = 32, Height = 32,
                HorizontalContentAlignment = HorizontalAlignment.Center };
            Grid.SetColumn(button, x + 1);
            Grid.SetRow(button, y + 1);
            button.Click += (_, _) => { edit.Move(x * Read(stepU), y * Read(stepV)); Preview(); };
            pad.Children.Add(button);
        }
        Direction(0, -1, 0);
        Direction(0, 1, 180);
        Direction(-1, 0, -90);
        Direction(1, 0, 90);
        var header = new StackPanel
        {
            Spacing = 10, Margin = new Thickness(0, 0, 0, 6),
            Children =
            {
                new TextBlock { Text = Language.menu_uveditor_moveallframes, Classes = { "heading" },
                    HorizontalAlignment = HorizontalAlignment.Center },
                pad, Pair(Language.menu_uveditor_moveamount, stepU, stepV), new Separator(),
                Pair(Language.menu_uveditor_setmanualuv, manualU, manualV),
                ActionButton(Language.menu_uveditor_setvalues, () => { edit.Set(Read(manualU), Read(manualV)); Preview(); }),
                new Separator(), new TextBlock { Text = Language.menu_uveditor_selectedframes, Classes = { "heading" } }
            }
        };
        var cancel = ActionButton(Language.menu_uveditor_cancel, () => Close());
        cancel.IsCancel = true;
        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8, Margin = new Thickness(0, 10, 0, 0),
            Children = { cancel, ActionButton(Language.menu_uveditor_restore, () => { edit.Restore(); Preview(); }),
                ActionButton(Language.menu_uveditor_ok, () =>
                {
                    using (operation.Lease.Enter())
                        edit.Apply();
                    Close();
                }) }
        };
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        Content = new DockPanel { Margin = new Thickness(12), Children = { header, footer, list } };
    }
}
