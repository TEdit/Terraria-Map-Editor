using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using TEdit.Editor;

namespace TEdit5.Views.Tools;

public sealed class SelectionModeStrip : StackPanel
{
    public static readonly StyledProperty<SelectionCombine> SelectedItemProperty =
        AvaloniaProperty.Register<SelectionModeStrip, SelectionCombine>(nameof(SelectedItem));
    public SelectionCombine SelectedItem
    {
        get => GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    public static readonly StyledProperty<IReadOnlyDictionary<SelectionCombine, string>?> HintsProperty =
        AvaloniaProperty.Register<SelectionModeStrip, IReadOnlyDictionary<SelectionCombine, string>?>(nameof(Hints));
    public IReadOnlyDictionary<SelectionCombine, string>? Hints
    {
        get => GetValue(HintsProperty);
        set => SetValue(HintsProperty, value);
    }

    private readonly Dictionary<SelectionCombine, ToggleButton> _buttons = [];

    public SelectionModeStrip()
    {
        Orientation = Orientation.Horizontal;
        Spacing = 2;
        foreach (var mode in new[] { SelectionCombine.Replace, SelectionCombine.Add, SelectionCombine.Subtract,
                     SelectionCombine.Intersect, SelectionCombine.Xor })
        {
            var label = ToolOptions.Label(mode);
            var button = new ToggleButton
            {
                Width = 32, Height = 28, Padding = new Thickness(4), Tag = mode,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                Content = new PathIcon { Width = 19, Height = 17, Data = Symbol(mode) }
            };
            AutomationProperties.SetName(button, label);
            ToolTip.SetTip(button, label);
            button.Click += (_, _) =>
            {
                SetCurrentValue(SelectedItemProperty, mode);
                UpdateButtons();
            };
            _buttons.Add(mode, button);
            Children.Add(button);
        }
        UpdateButtons();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SelectedItemProperty) UpdateButtons();
        if (change.Property == HintsProperty)
        {
            foreach (var (mode, button) in _buttons)
            {
                var label = ToolOptions.Label(mode);
                ToolTip.SetTip(button, Hints != null && Hints.TryGetValue(mode, out var keys) && keys.Length > 0 ? $"{label}  {keys}" : label);
            }
        }
    }

    private void UpdateButtons()
    {
        foreach (var (mode, button) in _buttons) button.IsChecked = mode == SelectedItem;
    }

    private static Geometry Symbol(SelectionCombine mode) => Geometry.Parse(mode switch
    {
        SelectionCombine.Add => "M0,0 H12 V5 H19 V17 H7 V12 H0 Z",
        SelectionCombine.Subtract => "M0,0 H12 V4 H6 V12 H0 Z M7,5 H19 V17 H7 Z M9,7 V15 H17 V7 Z",
        SelectionCombine.Intersect => "M0,0 H12 V5 H19 V17 H7 V12 H0 Z M2,2 V10 H7 V5 H10 V2 Z M12,7 V12 H9 V15 H17 V7 Z",
        SelectionCombine.Xor => "M0,0 H12 V5 H7 V12 H0 Z M12,5 H19 V17 H7 V12 H12 Z",
        _ => "M1,1 H18 V16 H1 Z"
    });
}
