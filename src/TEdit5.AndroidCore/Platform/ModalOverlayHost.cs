using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace TEdit5.Platform;

/// <summary>
/// Single-view overlay host for Android: hosts the root <see cref="MainWindow"/> and stacks
/// modal/non-modal <see cref="AndroidWindow"/> cards with SafeArea (notch/IME) padding and focus restoration.
/// </summary>
public sealed class ModalOverlayHost : Grid
{
    private sealed record ModalEntry(
        AndroidWindow Dialog,
        Control Container,
        Action Cancel,
        IInputElement? PreviousFocus);

    private readonly ContentPresenter _rootPresenter = new()
    {
        HorizontalAlignment = HorizontalAlignment.Stretch,
        VerticalAlignment = VerticalAlignment.Stretch
    };

    private readonly Grid _overlayLayer = new()
    {
        HorizontalAlignment = HorizontalAlignment.Stretch,
        VerticalAlignment = VerticalAlignment.Stretch
    };

    private readonly List<ModalEntry> _modals = [];
    private AndroidWindow? _rootWindow;

    public static ModalOverlayHost? Current { get; private set; }

    internal Avalonia.Controls.TopLevel? HostTopLevel => Avalonia.Controls.TopLevel.GetTopLevel(this);

    internal AndroidWindow? ActiveWindow => _modals.Count > 0 ? _modals[^1].Dialog : _rootWindow;

    public ModalOverlayHost(Control rootContent)
    {
        Background = new SolidColorBrush(Color.Parse("#181A20"));
        if (rootContent is AndroidWindow rootWindow)
        {
            _rootWindow = rootWindow;
            rootWindow.IsVisible = true;
            rootWindow.MarkRootOpened();
        }
        _rootPresenter.Content = rootContent;
        Children.Add(_rootPresenter);
        Children.Add(_overlayLayer);

        AttachedToVisualTree += (_, _) =>
        {
            Current = this;
            if (_rootWindow != null)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    _rootWindow.RaiseOpened();
                    _rootWindow.RaiseActive(true);
                }, DispatcherPriority.Loaded);
            }
        };
        DetachedFromVisualTree += (_, _) =>
        {
            if (ReferenceEquals(Current, this)) Current = null;
        };
    }

    public void SetSafeAreaPadding(Thickness padding)
    {
        _rootPresenter.Margin = padding;
        _overlayLayer.Margin = padding;
    }

    public bool HasActiveModal => _modals.Count > 0;

    public bool TryDismissTopModal()
    {
        if (_modals.Count == 0) return false;
        _modals[^1].Cancel();
        return true;
    }

    public void Activate(AndroidWindow window)
    {
        if (_modals.Count == 0) return;
        int idx = _modals.FindIndex(m => ReferenceEquals(m.Dialog, window));
        if (idx < 0 || idx == _modals.Count - 1) return;

        var entry = _modals[idx];
        var previousActive = ActiveWindow;
        _modals.RemoveAt(idx);
        _modals.Add(entry);
        _overlayLayer.Children.Remove(entry.Container);
        _overlayLayer.Children.Add(entry.Container);
        previousActive?.RaiseActive(false);
        window.RaiseActive(true);
    }

    public static Task<TResult> ShowAsync<TResult>(Control? owner, AndroidWindow dialog, bool modal = true)
    {
        var host = Current;
        if (host == null)
        {
            // For int dialog results (e.g. DialogService button index), return -1 (cancelled) instead of 0 (button 0).
            if (typeof(TResult) == typeof(int))
                return Task.FromResult((TResult)(object)(-1));
            return Task.FromResult(default(TResult)!);
        }

        return host.PushOverlayAsync<TResult>(dialog, modal);
    }

    private Task<TResult> PushOverlayAsync<TResult>(AndroidWindow dialog, bool modal)
    {
        var tcs = new TaskCompletionSource<TResult>(TaskCreationOptions.RunContinuationsAsynchronously);

        var previousActive = ActiveWindow;
        var restoreFocus = HostTopLevel?.FocusManager?.GetFocusedElement();

        double requestedWidth = double.IsNaN(dialog.Width) ? double.NaN : dialog.Width;
        double requestedHeight = double.IsNaN(dialog.Height) ? double.NaN : dialog.Height;
        double origWidth = dialog.Width;
        double origHeight = dialog.Height;
        double origMinWidth = dialog.MinWidth;
        double origMinHeight = dialog.MinHeight;
        var origHAlign = dialog.HorizontalAlignment;
        var origVAlign = dialog.VerticalAlignment;

        dialog.Width = double.NaN;
        dialog.Height = double.NaN;
        dialog.MinWidth = 0;
        dialog.MinHeight = 0;
        dialog.HorizontalAlignment = HorizontalAlignment.Stretch;
        dialog.VerticalAlignment = VerticalAlignment.Stretch;

        var titleText = new TextBlock
        {
            FontWeight = FontWeight.SemiBold,
            FontSize = 15,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        titleText.Bind(TextBlock.TextProperty, dialog.GetObservable(AndroidWindow.TitleProperty));
        if (string.IsNullOrWhiteSpace(titleText.Text))
            titleText.Text = string.IsNullOrWhiteSpace(dialog.Title) ? "TEdit" : dialog.Title;

        var closeBtn = new Button
        {
            Content = "✕",
            MinWidth = 34,
            MinHeight = 32,
            Padding = new Thickness(8, 2),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            IsTabStop = false
        };

        var header = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#252830")),
            BorderBrush = new SolidColorBrush(Color.Parse("#3A3F4B")),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(14, 8),
            Child = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                Children = { titleText, closeBtn }
            }
        };
        Grid.SetColumn(closeBtn, 1);

        var bodyHost = new Grid
        {
            Margin = new Thickness(0),
            Children = { dialog }
        };

        var cardGrid = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*"),
            Children = { header, bodyHost }
        };
        Grid.SetRow(bodyHost, 1);

        var card = new Border
        {
            Focusable = true,
            Background = new SolidColorBrush(Color.Parse("#1E2028")),
            BorderBrush = new SolidColorBrush(Color.Parse("#485060")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            ClipToBounds = true,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = cardGrid
        };

        var backdrop = new Border
        {
            Background = modal ? new SolidColorBrush(Color.FromArgb(165, 0, 0, 0)) : Brushes.Transparent,
            Padding = new Thickness(16),
            Child = card
        };

        void UpdateCardLayout()
        {
            double availW = _overlayLayer.Bounds.Width > 80
                ? _overlayLayer.Bounds.Width
                : (Bounds.Width > 80 ? Bounds.Width - _overlayLayer.Margin.Left - _overlayLayer.Margin.Right : 900);
            double availH = _overlayLayer.Bounds.Height > 80
                ? _overlayLayer.Bounds.Height
                : (Bounds.Height > 80 ? Bounds.Height - _overlayLayer.Margin.Top - _overlayLayer.Margin.Bottom : 640);
            bool narrow = availW < 640;
            double pad = narrow ? 6 : 16;
            backdrop.Padding = new Thickness(pad);
            double maxCardW = Math.Max(240, availW - pad * 2);
            double maxCardH = Math.Max(220, availH - pad * 2);

            card.MaxWidth = maxCardW;
            card.MaxHeight = maxCardH;
            card.MinWidth = Math.Min(narrow ? 280 : 320, maxCardW);
            card.Width = double.IsNaN(requestedWidth)
                ? (narrow ? maxCardW : double.NaN)
                : Math.Min(requestedWidth, maxCardW);
            card.Height = double.IsNaN(requestedHeight)
                ? double.NaN
                : Math.Min(requestedHeight + 48, maxCardH);

            card.Classes.Set("narrow", narrow);
            dialog.Classes.Set("narrow", narrow);
        }

        UpdateCardLayout();
        EventHandler<SizeChangedEventArgs> onHostResized = (_, _) => UpdateCardLayout();
        _overlayLayer.SizeChanged += onHostResized;

        bool completed = false;
        ModalEntry? entry = null;
        void Finish(object? rawResult)
        {
            if (completed) return;
            completed = true;
            _overlayLayer.SizeChanged -= onHostResized;
            dialog.Classes.Remove("narrow");

            bool wasActive = ReferenceEquals(ActiveWindow, dialog);
            _overlayLayer.Children.Remove(backdrop);
            bodyHost.Children.Remove(dialog);
            dialog.IsVisible = false;
            dialog.Width = origWidth;
            dialog.Height = origHeight;
            dialog.MinWidth = origMinWidth;
            dialog.MinHeight = origMinHeight;
            dialog.HorizontalAlignment = origHAlign;
            dialog.VerticalAlignment = origVAlign;

            if (entry != null)
                _modals.Remove(entry);

            if (wasActive)
            {
                dialog.RaiseActive(false);
                var next = ActiveWindow;
                next?.RaiseActive(true);

                // Match WindowHost focus restoration when closing overlays.
                if (restoreFocus is Visual { IsEffectivelyVisible: true } and InputElement { IsEffectivelyEnabled: true } element)
                    element.Focus();
                else
                    next?.Focus();
            }

            if (rawResult is TResult typed)
                tcs.TrySetResult(typed);
            else
                tcs.TrySetResult(default!);
        }

        entry = new ModalEntry(dialog, backdrop, () => dialog.Close(), restoreFocus);
        dialog.ModalCloseHandler = Finish;
        closeBtn.Click += (_, _) => dialog.Close();

        previousActive?.RaiseActive(false);
        _modals.Add(entry);
        _overlayLayer.Children.Add(backdrop);
        dialog.RaiseActive(true);

        Dispatcher.UIThread.Post(() =>
        {
            if (completed) return;
            if (!dialog.IsKeyboardFocusWithin)
                dialog.Focus();
            dialog.RaiseOpened();
            // Prevent TextBoxes (e.g. Settings SearchBox) from auto-focusing on open and
            // popping up the Android soft keyboard until the user explicitly taps the input.
            if (HostTopLevel?.FocusManager?.GetFocusedElement() is TextBox)
                card.Focus();
        }, DispatcherPriority.Loaded);

        return tcs.Task;
    }
}
