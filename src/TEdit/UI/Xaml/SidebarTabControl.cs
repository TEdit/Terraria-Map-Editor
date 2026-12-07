using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using TEdit.ViewModel;

namespace TEdit.UI.Xaml;

public class SidebarTabControl : TabControl
{
    public static readonly RoutedCommand OpenPanelCommand = new(nameof(OpenPanelCommand), typeof(SidebarTabControl));

    public static readonly DependencyProperty IsPanelPickerOpenProperty =
        DependencyProperty.Register(nameof(IsPanelPickerOpen), typeof(bool), typeof(SidebarTabControl),
            new PropertyMetadata(false, OnPanelPickerChanged));

    public bool IsPanelPickerOpen
    {
        get => (bool)GetValue(IsPanelPickerOpenProperty);
        set => SetValue(IsPanelPickerOpenProperty, value);
    }

    public event EventHandler PanelPickerOpened;
    public event EventHandler CurrentShortcutClicked;
    private TabItem? _pressedShortcut;
    private Point _pressPoint;
    private long _pressStarted;
    internal static readonly TimeSpan ReorderHold = TimeSpan.FromMilliseconds(300);

    public SidebarTabControl()
    {
        CommandBindings.Add(new CommandBinding(OpenPanelCommand, OpenPanel, CanOpenPanel));
    }

    protected override void OnInitialized(EventArgs e)
    {
        base.OnInitialized(e);
        for (var index = 0; index < Items.Count; index++)
        {
            if (Items[index] is TabItem item)
                item.Header = SidebarPanel.ByIndex[index];
        }
    }

    protected override void OnSelectionChanged(SelectionChangedEventArgs e)
    {
        base.OnSelectionChanged(e);
        if (ReferenceEquals(e.Source, this))
            SetCurrentValue(IsPanelPickerOpenProperty, false);
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        if (e.Handled || e.OriginalSource is not DependencyObject source ||
            ContainerFromElement(this, source) is not TabItem { IsEnabled: true } item ||
            VisualTreeHelper.GetParent(item) is not OverflowTabPanel)
            return;

        if (!CaptureMouse())
            return;
        _pressedShortcut = item;
        _pressPoint = e.GetPosition(this);
        _pressStarted = Stopwatch.GetTimestamp();
        e.Handled = true;
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);
        if (_pressedShortcut?.Header is not SidebarPanel panel)
            return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            ReleaseMouseCapture();
            return;
        }

        var delta = e.GetPosition(this) - _pressPoint;
        if (!IsReorderGesture(Stopwatch.GetElapsedTime(_pressStarted), delta))
            return;

        _pressedShortcut = null;
        ReleaseMouseCapture();
        e.Handled = true;
        DragDrop.DoDragDrop(this, new DataObject(typeof(SidebarPanel), panel), DragDropEffects.Move);
    }

    internal static bool IsReorderGesture(TimeSpan elapsed, Vector delta) =>
        elapsed >= ReorderHold && (Math.Abs(delta.X) >= SystemParameters.MinimumHorizontalDragDistance ||
                                   Math.Abs(delta.Y) >= SystemParameters.MinimumVerticalDragDistance);

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonUp(e);
        if (_pressedShortcut is not TabItem item)
            return;

        var hit = InputHitTest(e.GetPosition(this)) as DependencyObject;
        ReleaseMouseCapture();
        e.Handled = true;
        if (hit == null || !ReferenceEquals(ContainerFromElement(this, hit), item))
            return;

        var wasCurrent = ReferenceEquals(SelectedItem, item);
        if (IsPanelPickerOpen)
            SetCurrentValue(IsPanelPickerOpenProperty, false);
        else if (wasCurrent)
        {
            CurrentShortcutClicked?.Invoke(this, EventArgs.Empty);
            return;
        }

        SetCurrentValue(SelectedItemProperty, item);
        item.Focus();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (!IsMouseCaptured)
            _pressedShortcut = null;
    }

    private static void OnPanelPickerChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        var control = (SidebarTabControl)sender;
        if ((bool)e.NewValue)
            control.PanelPickerOpened?.Invoke(control, EventArgs.Empty);
    }

    private void CanOpenPanel(object sender, CanExecuteRoutedEventArgs e)
    {
        e.CanExecute = e.Parameter is SidebarPanel panel &&
            (int)panel.Id < Items.Count &&
            Items[(int)panel.Id] is TabItem { Tag: not false, IsEnabled: true };
        e.Handled = true;
    }

    private void OpenPanel(object sender, ExecutedRoutedEventArgs e)
    {
        if (e.Parameter is SidebarPanel panel)
        {
            SetCurrentValue(SelectedIndexProperty, (int)panel.Id);
            SetCurrentValue(IsPanelPickerOpenProperty, false);
        }
        e.Handled = true;
    }
}
