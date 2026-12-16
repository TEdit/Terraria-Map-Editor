using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using TEdit.Properties;

namespace TEdit5.Platform;

/// <summary>The page's root view. The first window fills the page. Later windows float above it.</summary>
public sealed class WindowHost : Panel
{
    private readonly List<Layer> _layers = [];
    public static WindowHost? Current { get; private set; }
    internal Avalonia.Controls.TopLevel? Root => Avalonia.Controls.TopLevel.GetTopLevel(this);
    internal BrowserWindow? Active => _layers.LastOrDefault()?.Window;

    public WindowHost()
    {
        Current = this;
        // The shared theme sets these on Window, which no browser control derives from. Text values are inherited.
        Background = Brush.Parse("#2D2D2D");
        TextElement.SetForeground(this, Brush.Parse("#CCC"));
        TextElement.SetFontSize(this, 12);
        SizeChanged += (_, _) => { foreach (var layer in _layers) layer.Fit(Bounds.Size); };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Root?.AddHandler(KeyDownEvent, ForwardStrayKey);
    }

    // Focus disappears with a removed control, such as the viewport of a replaced world. Keys then go to the
    // page's root, above every window. A native window would still receive them.
    private void ForwardStrayKey(object? sender, KeyEventArgs e)
    {
        if (e.Handled || e.Source != sender || Active is not { } window) return;
        window.Focus();
        var copy = new KeyEventArgs
        {
            RoutedEvent = KeyDownEvent, Source = window, Key = e.Key, KeyModifiers = e.KeyModifiers,
            PhysicalKey = e.PhysicalKey, KeySymbol = e.KeySymbol, KeyDeviceType = e.KeyDeviceType
        };
        window.RaiseEvent(copy);
        e.Handled = copy.Handled;
    }

    internal void Add(BrowserWindow window, bool modal)
    {
        var previous = Active;
        var layer = new Layer(this, window, modal, main: _layers.Count == 0,
            previous == null ? null : Root?.FocusManager?.GetFocusedElement());
        _layers.Add(layer);
        Children.Add(layer);
        layer.Fit(Bounds.Size);
        previous?.RaiseActive(false);
        window.RaiseActive(true);
    }

    internal void Remove(BrowserWindow window)
    {
        if (_layers.Find(l => l.Window == window) is not { } layer) return;
        bool active = Active == window;
        _layers.Remove(layer);
        layer.Detach();
        Children.Remove(layer);
        if (!active) return;
        window.RaiseActive(false);
        Active?.RaiseActive(true);
        // Keyboard shortcuts bubble from the focused element, so always return focus to the next window.
        if (layer.Restore is Visual { IsEffectivelyVisible: true } and InputElement { IsEffectivelyEnabled: true } element)
            element.Focus();
        else Active?.Focus();
    }

    internal void Activate(BrowserWindow window)
    {
        int index = _layers.FindIndex(l => l.Window == window);
        if (index <= 0 || index == _layers.Count - 1 || _layers.Skip(index + 1).Any(l => l.Modal)) return;
        var layer = _layers[index];
        Active?.RaiseActive(false);
        _layers.RemoveAt(index);
        _layers.Add(layer);
        Children.Move(Children.IndexOf(layer), Children.Count - 1);
        window.RaiseActive(true);
    }

    private sealed class Layer : Panel
    {
        private readonly Border? _frame;
        private readonly Control? _caption;
        private readonly double _minWidth, _minHeight, _maxWidth, _maxHeight;
        private readonly TranslateTransform _offset = new();
        private Point? _drag;
        public BrowserWindow Window { get; }
        public bool Modal { get; }
        public IInputElement? Restore { get; }

        public Layer(WindowHost host, BrowserWindow window, bool modal, bool main, IInputElement? restore)
        {
            Window = window;
            Modal = modal;
            Restore = restore;
            (_minWidth, _minHeight, _maxWidth, _maxHeight) =
                (window.MinWidth, window.MinHeight, window.MaxWidth, window.MaxHeight);
            KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
            // Avalonia focuses the nearest focusable ancestor of a click, which is at least the window itself.
            window.AddHandler(PointerPressedEvent, (_, _) => host.Activate(window),
                RoutingStrategies.Bubble, handledEventsToo: true);
            if (main)
            {
                window.Width = window.Height = double.NaN;
                window.MinWidth = window.MinHeight = 0;
                Children.Add(window);
                return;
            }

            if (window.SizeToContent is SizeToContent.Height or SizeToContent.WidthAndHeight) window.Height = double.NaN;
            if (window.SizeToContent is SizeToContent.Width or SizeToContent.WidthAndHeight) window.Width = double.NaN;
            if (modal) Children.Add(new Border { Background = Brush.Parse("#80000000") });
            var title = new TextBlock
            {
                Margin = new Thickness(12, 0), VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeight.SemiBold
            };
            title.Bind(TextBlock.TextProperty, window.GetObservable(BrowserWindow.TitleProperty));
            var close = new Button
            {
                // Drawn, because the page has no font with a close symbol.
                Content = new Avalonia.Controls.Shapes.Path
                {
                    Data = Geometry.Parse("M0,0 L9,9 M9,0 L0,9"), Stroke = Brushes.White, StrokeThickness = 1.2
                },
                Width = 40, Height = 30, Padding = default, Background = Brushes.Transparent, IsTabStop = false,
                HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetName(close, Language.common_close);
            close.Click += (_, _) => window.Close();
            DockPanel.SetDock(close, Dock.Right);
            var bar = new DockPanel { Height = 30, Background = Brush.Parse("#1B1B1B"), Children = { close, title } };
            _caption = bar;
            bar.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(bar).Properties.IsLeftButtonPressed) return;
                host.Activate(window);
                _drag = e.GetPosition(this) - new Point(_offset.X, _offset.Y);
                e.Pointer.Capture(bar);
            };
            bar.PointerMoved += (_, e) =>
            {
                if (_drag is not { } start) return;
                var next = e.GetPosition(this) - start;
                Move(next.X, next.Y);
            };
            bar.PointerReleased += (_, e) => { _drag = null; e.Pointer.Capture(null); };
            bar.PointerCaptureLost += (_, _) => _drag = null;

            var body = new Panel { Children = { window } };
            if (window.CanResize && window.SizeToContent == SizeToContent.Manual)
            {
                var grip = new Thumb
                {
                    Width = 14, Height = 14, Cursor = new Cursor(StandardCursorType.BottomRightCorner), Opacity = 0,
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom
                };
                grip.DragDelta += (_, e) =>
                {
                    // The frame stays centered, so shift it by half of the growth to pin its top-left corner.
                    var before = window.Bounds.Size;
                    window.Width = Math.Clamp(before.Width + e.Vector.X, Math.Max(160, window.MinWidth), window.MaxWidth);
                    window.Height = Math.Clamp(before.Height + e.Vector.Y, Math.Max(100, window.MinHeight), window.MaxHeight);
                    Move(_offset.X + (window.Width - before.Width) / 2, _offset.Y + (window.Height - before.Height) / 2);
                };
                body.Children.Add(grip);
            }
            DockPanel.SetDock(bar, Dock.Top);
            _frame = new Border
            {
                Background = window.Background ?? Brush.Parse("#2D2D2D"), BorderBrush = Brush.Parse("#555"),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), ClipToBounds = true,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                BoxShadow = BoxShadows.Parse("0 8 32 0 #80000000"), RenderTransform = _offset,
                Child = new DockPanel { Children = { bar, body } }
            };
            Children.Add(_frame);
        }

        // Keep part of the title bar reachable.
        private void Move(double x, double y)
        {
            if (_frame == null || _caption == null) return;
            double across = Math.Max(0, (Bounds.Width + _frame.Bounds.Width) / 2 - 80);
            double above = Math.Max(0, (Bounds.Height - _frame.Bounds.Height) / 2);
            _offset.X = Math.Clamp(x, -across, across);
            _offset.Y = Math.Clamp(y, -above, Math.Max(-above, Bounds.Height - above - _caption.Bounds.Height));
        }

        public void Fit(Size page)
        {
            if (_frame == null || page.Width <= 0 || page.Height <= 0) return;
            double width = Math.Max(160, page.Width - 18), height = Math.Max(100, page.Height - 48);
            Window.MinWidth = Math.Min(_minWidth, width);
            Window.MinHeight = Math.Min(_minHeight, height);
            Window.MaxWidth = Math.Min(_maxWidth, width);
            Window.MaxHeight = Math.Min(_maxHeight, height);
            Move(_offset.X, _offset.Y);
        }

        // A closed window may be inspected or reused by its owner, so release it from this layer.
        public void Detach()
        {
            (Window.Parent as Panel)?.Children.Remove(Window);
            (Window.MinWidth, Window.MinHeight, Window.MaxWidth, Window.MaxHeight) = (_minWidth, _minHeight, _maxWidth, _maxHeight);
        }
    }
}
