using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using TEdit.Properties;
using TEdit5.ViewModels;
using Button = Avalonia.Controls.Button;
using Orientation = Avalonia.Layout.Orientation;
using ToggleButton = Avalonia.Controls.Primitives.ToggleButton;

namespace TEdit5.Android.Controls;

/// <summary>
/// Minimal floating touch helper bar at the bottom of the world viewport.
/// Defaults to collapsed (only a compact modifier toggle for Shift/Ctrl without a hardware keyboard),
/// and automatically surfaces context-only actions (Deselect / Paste controls) when active.
/// </summary>
internal sealed class TouchActionBar : Border
{
    private readonly MainWindowViewModel _vm;
    private DocumentViewModel? _doc;
    private SkiaWorldRenderBox? _viewport;

    private readonly ToggleButton _collapseToggle;
    private readonly StackPanel _modifiersPanel;
    private readonly ToggleButton _shiftToggle;
    private readonly ToggleButton _ctrlToggle;
    private readonly StackPanel _pasteGroup;
    private readonly Button _pasteAcceptBtn;

    public TouchActionBar(MainWindowViewModel vm)
    {
        _vm = vm;
        Classes.Add("touch-bar");
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Bottom;
        Margin = new Thickness(8, 0, 8, 8);
        Padding = new Thickness(5, 3);
        CornerRadius = new CornerRadius(16);
        Background = new SolidColorBrush(Color.Parse("#D81C2028"));
        BorderBrush = new SolidColorBrush(Color.Parse("#506078"));
        BorderThickness = new Thickness(1);

        _collapseToggle = CreateToggle("⌨", Language.android_touch_toggle_bar);
        _collapseToggle.IsChecked = false;
        _collapseToggle.MinWidth = 32;
        _collapseToggle.IsCheckedChanged += (_, _) =>
        {
            bool expanded = _collapseToggle.IsChecked == true;
            if (_modifiersPanel != null)
                _modifiersPanel.IsVisible = expanded;
            if (!expanded)
                ClearModifiers();
        };

        _shiftToggle = CreateToggle("Shift", "Shift");
        _shiftToggle.IsCheckedChanged += (_, _) => SyncModifiersToViewport();

        _ctrlToggle = CreateToggle("Ctrl", "Ctrl");
        _ctrlToggle.IsCheckedChanged += (_, _) => SyncModifiersToViewport();

        _modifiersPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            IsVisible = false,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { _shiftToggle, _ctrlToggle }
        };

        _pasteAcceptBtn = CreateButton("✓", Language.paste_tooltip_accept);
        _pasteAcceptBtn.Background = new SolidColorBrush(Color.Parse("#3B8C45"));
        _pasteAcceptBtn.Foreground = Brushes.White;
        _pasteAcceptBtn.Click += async (_, _) =>
        {
            if (_doc?.Paste is { } paste)
                await paste.AcceptAsync();
        };

        var rotateBtn = CreateButton("↻", Language.paste_tooltip_rotate_cw);
        rotateBtn.Click += (_, _) => _doc?.Paste?.RotateCW();

        var flipBtn = CreateButton("⇄", Language.paste_tooltip_flip_h);
        flipBtn.Click += (_, _) => _doc?.Paste?.FlipH();

        var cancelPasteBtn = CreateButton("✕", Language.paste_tooltip_cancel);
        cancelPasteBtn.Click += (_, _) => _doc?.Paste?.Cancel();

        _pasteGroup = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            IsVisible = false,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { _pasteAcceptBtn, rotateBtn, flipBtn, cancelPasteBtn }
        };

        Child = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { _collapseToggle, _modifiersPanel, _pasteGroup }
        };

        AttachedToVisualTree += OnAttached;
        DetachedFromVisualTree += OnDetached;
    }

    private void OnAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        _vm.PropertyChanged += OnVmChanged;
        SkiaWorldRenderBox.ActiveViewportChanged += OnActiveViewportChanged;
        OnActiveViewportChanged(SkiaWorldRenderBox.ActiveViewport);
        BindDocument(_vm.SelectedDocument);
        RefreshState();
    }

    private void OnDetached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        _vm.PropertyChanged -= OnVmChanged;
        SkiaWorldRenderBox.ActiveViewportChanged -= OnActiveViewportChanged;
        _viewport = null;
        BindDocument(null);
    }

    private void OnActiveViewportChanged(SkiaWorldRenderBox? vp)
    {
        if (ReferenceEquals(_viewport, vp)) return;
        _viewport = vp;
        if (_viewport != null)
            SyncModifiersToViewport();
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null or "" or nameof(MainWindowViewModel.SelectedDocument) or nameof(MainWindowViewModel.HasWorld) or nameof(MainWindowViewModel.IsIdle))
        {
            Dispatcher.UIThread.Post(() =>
            {
                BindDocument(_vm.SelectedDocument);
                RefreshState();
            });
        }
    }

    private void BindDocument(DocumentViewModel? doc)
    {
        if (ReferenceEquals(_doc, doc)) return;
        if (_doc != null)
        {
            _doc.PropertyChanged -= OnDocPropertyChanged;
            _doc.Selection.PropertyChanged -= OnDocPropertyChanged;
        }
        _doc = doc;
        if (_doc != null)
        {
            _doc.PropertyChanged += OnDocPropertyChanged;
            _doc.Selection.PropertyChanged += OnDocPropertyChanged;
        }
    }

    private void OnDocPropertyChanged(object? sender, PropertyChangedEventArgs e) =>
        Dispatcher.UIThread.Post(RefreshState);

    private void SyncModifiersToViewport()
    {
        if (_viewport == null) return;
        var mods = KeyModifiers.None;
        if (_shiftToggle.IsChecked == true) mods |= KeyModifiers.Shift;
        if (_ctrlToggle.IsChecked == true) mods |= KeyModifiers.Control;
        _viewport.TouchModifiers = mods;
    }

    private void RefreshState()
    {
        IsVisible = _vm.HasWorld;
        bool idle = _vm.IsIdle && _doc is { Operation: null };
        bool hasPaste = _doc?.Paste != null;

        _collapseToggle.IsVisible = !hasPaste;
        if (hasPaste)
        {
            _modifiersPanel.IsVisible = false;
            ClearModifiers();
        }
        else
        {
            bool expanded = _collapseToggle.IsChecked == true;
            _modifiersPanel.IsVisible = expanded;
            if (!expanded) ClearModifiers();
        }

        _pasteGroup.IsVisible = hasPaste;
        _pasteAcceptBtn.IsEnabled = idle;
    }

    private void ClearModifiers()
    {
        if (_shiftToggle != null) _shiftToggle.IsChecked = false;
        if (_ctrlToggle != null) _ctrlToggle.IsChecked = false;
        SyncModifiersToViewport();
    }

    private static Button CreateButton(string text, string tooltip)
    {
        var btn = new Button
        {
            Content = text,
            FontSize = 12,
            MinWidth = 32,
            MinHeight = 30,
            Padding = new Thickness(8, 3),
            CornerRadius = new CornerRadius(12),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            IsTabStop = false
        };
        ToolTip.SetTip(btn, tooltip);
        return btn;
    }

    private static ToggleButton CreateToggle(string text, string tooltip)
    {
        var btn = new ToggleButton
        {
            Content = text,
            FontSize = 12,
            MinWidth = 32,
            MinHeight = 30,
            Padding = new Thickness(8, 3),
            CornerRadius = new CornerRadius(12),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            IsTabStop = false
        };
        ToolTip.SetTip(btn, tooltip);
        return btn;
    }
}
