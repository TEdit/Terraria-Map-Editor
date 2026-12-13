using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using TEdit.Properties;
using TEdit5.Services;
using TEdit5.ViewModels.Tools;

namespace TEdit5.Views.Tools;

internal sealed class InputCaptureRow : Grid
{
    private readonly Window _owner;
    private readonly ShortcutDraft _draft;
    private readonly ShortcutDefinition _action;

    public InputCaptureRow(Window owner, ShortcutDraft draft, ShortcutDefinition action)
    {
        _owner = owner;
        _draft = draft;
        _action = action;
        ColumnDefinitions = new ColumnDefinitions("2*,3*,Auto,Auto");
        RowDefinitions = new RowDefinitions("Auto,Auto");
        ColumnSpacing = 4;
        var name = new TextBlock
        {
            Text = action.Label, VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap
        };
        ToolTip.SetTip(name, string.IsNullOrEmpty(action.Description) ? action.Label : action.Description);
        ToolTip.SetShowOnDisabled(name, true);
        Children.Add(name);
        var gestures = new ItemsControl
        {
            ItemsSource = draft.Keys(action.Id),
            ItemsPanel = new FuncTemplate<Panel?>(() => new WrapPanel()),
            ItemTemplate = new FuncDataTemplate<ShortcutGesture>((gesture, _) => gesture == null ? null : Chip(gesture))
        };
        SetColumn(gestures, 1);
        Children.Add(gestures);

        var plus = EditorIcons.Create("Dismiss20", 12);
        plus.RenderTransform = new RotateTransform(45);
        var add = ActionButton(plus, Language.settings_keybind_add_tooltip);
        add.Click += async (_, _) =>
        {
            var gesture = await new InputCaptureWindow().ShowDialog<ShortcutGesture?>(_owner);
            if (gesture != null) await ReportConflictAsync(_draft.Add(_action, gesture));
        };
        SetColumn(add, 2);
        Children.Add(add);
        var reset = ActionButton(Language.common_reset, Language.settings_keybind_reset_tooltip);
        reset.Click += async (_, _) => await ReportConflictAsync(_draft.Reset(_action));
        SetColumn(reset, 3);
        Children.Add(reset);
        SizeChanged += (_, args) =>
        {
            bool compact = args.NewSize.Width < 440;
            SetColumnSpan(name, compact ? 2 : 1);
            SetColumn(gestures, compact ? 0 : 1);
            SetColumnSpan(gestures, compact ? 4 : 1);
            SetRow(gestures, compact ? 1 : 0);
        };
    }

    private static Button ActionButton(object content, string label)
    {
        var button = new Button { Content = content, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(button, label);
        AutomationProperties.SetName(button, label);
        return button;
    }

    private Control Chip(ShortcutGesture gesture)
    {
        var remove = ActionButton(EditorIcons.Create("Dismiss20", 9), Language.settings_keybind_remove_tooltip);
        remove.Background = Brushes.Transparent;
        remove.Padding = new Thickness(2, 0);
        remove.BorderThickness = new Thickness(0);
        remove.MinHeight = 16;
        remove.Click += (_, _) => _draft.Remove(_action, gesture);
        return new Border
        {
            Background = Brush.Parse("#3A3A3A"), CornerRadius = new CornerRadius(3),
            Padding = new Thickness(6, 2), Margin = new Thickness(0, 1, 4, 1),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 4,
                Children =
                {
                    new TextBlock { Text = gesture.ToString(), VerticalAlignment = VerticalAlignment.Center, FontSize = 11 },
                    remove
                }
            }
        };
    }

    private async Task ReportConflictAsync(string? message)
    {
        if (message != null) await DialogService.MessageAsync(_owner, Language.common_error, message);
    }
}
