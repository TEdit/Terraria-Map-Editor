using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.LogicalTree;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;

namespace TEdit5.Platform;

public sealed class AndroidClosingEventArgs : CancelEventArgs
{
    public WindowCloseReason CloseReason => WindowCloseReason.WindowClosing;
}

/// <summary>Reports the host viewport as the sole screen on Android.</summary>
public sealed class AndroidScreens
{
    public sealed record Screen(PixelRect WorkingArea, double Scaling);

    public Screen? Primary => ModalOverlayHost.Current is not { } host ? null :
        new(PixelRect.FromRect(new Rect(host.Bounds.Size), host.HostTopLevel?.RenderScaling ?? 1.0),
            host.HostTopLevel?.RenderScaling ?? 1.0);

    public Screen? ScreenFromWindow(AndroidWindow window) => Primary;

    public Screen? ScreenFromPoint(PixelPoint point) => Primary;
}

/// <summary>
/// Mobile counterpart of Avalonia's desktop <see cref="Avalonia.Controls.Window"/>.
/// Desktop views and dialogs linked into <c>TEdit5.AndroidCore</c> bind to this class via
/// <c>GlobalUsings.cs</c> and <c>RewriteWindowMarkup</c>, rendering inside <see cref="ModalOverlayHost"/>.
/// </summary>
public class AndroidWindow : ContentControl
{
    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<AndroidWindow, string?>(nameof(Title));

    public static readonly StyledProperty<WindowIcon?> IconProperty =
        AvaloniaProperty.Register<AndroidWindow, WindowIcon?>(nameof(Icon));

    public static readonly StyledProperty<SizeToContent> SizeToContentProperty =
        AvaloniaProperty.Register<AndroidWindow, SizeToContent>(nameof(SizeToContent));

    public static readonly StyledProperty<WindowStartupLocation> WindowStartupLocationProperty =
        AvaloniaProperty.Register<AndroidWindow, WindowStartupLocation>(nameof(WindowStartupLocation));

    public static readonly StyledProperty<bool> CanResizeProperty =
        AvaloniaProperty.Register<AndroidWindow, bool>(nameof(CanResize), true);

    public static readonly StyledProperty<bool> CanMinimizeProperty =
        AvaloniaProperty.Register<AndroidWindow, bool>(nameof(CanMinimize), true);

    public static readonly StyledProperty<bool> CanMaximizeProperty =
        AvaloniaProperty.Register<AndroidWindow, bool>(nameof(CanMaximize), true);

    public static readonly StyledProperty<bool> ShowInTaskbarProperty =
        AvaloniaProperty.Register<AndroidWindow, bool>(nameof(ShowInTaskbar), true);

    public static readonly StyledProperty<bool> ShowActivatedProperty =
        AvaloniaProperty.Register<AndroidWindow, bool>(nameof(ShowActivated), true);

    public static readonly StyledProperty<WindowState> WindowStateProperty =
        AvaloniaProperty.Register<AndroidWindow, WindowState>(nameof(WindowState), WindowState.Normal);

    internal Action<object?>? ModalCloseHandler { get; set; }
    private bool _open;

    protected override Type StyleKeyOverride => typeof(ContentControl);

    public string? Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public WindowIcon? Icon { get => GetValue(IconProperty); set => SetValue(IconProperty, value); }
    public SizeToContent SizeToContent { get => GetValue(SizeToContentProperty); set => SetValue(SizeToContentProperty, value); }
    public WindowStartupLocation WindowStartupLocation { get => GetValue(WindowStartupLocationProperty); set => SetValue(WindowStartupLocationProperty, value); }
    public bool CanResize { get => GetValue(CanResizeProperty); set => SetValue(CanResizeProperty, value); }
    public bool CanMinimize { get => GetValue(CanMinimizeProperty); set => SetValue(CanMinimizeProperty, value); }
    public bool CanMaximize { get => GetValue(CanMaximizeProperty); set => SetValue(CanMaximizeProperty, value); }
    public bool ShowInTaskbar { get => GetValue(ShowInTaskbarProperty); set => SetValue(ShowInTaskbarProperty, value); }
    public bool ShowActivated { get => GetValue(ShowActivatedProperty); set => SetValue(ShowActivatedProperty, value); }
    public WindowState WindowState { get => GetValue(WindowStateProperty); set => SetValue(WindowStateProperty, value); }
    public PixelPoint Position { get; set; }
    public WindowDecorations WindowDecorations { get; set; }
    public bool Topmost { get; set; }
    public AndroidWindow? Owner { get; private set; }
    public bool IsActive => _open && ReferenceEquals(ModalOverlayHost.Current?.ActiveWindow, this);
    public Size ClientSize => Bounds.Size;
    public double RenderScaling => NativeTopLevel?.RenderScaling ?? 1.0;
    public IReadOnlyList<WindowTransparencyLevel> TransparencyLevelHint { get; set; } = [];
    public AndroidScreens Screens { get; } = new();

    private Avalonia.Controls.TopLevel? NativeTopLevel =>
        Avalonia.Controls.TopLevel.GetTopLevel(this) ?? ModalOverlayHost.Current?.HostTopLevel;

    public IStorageProvider StorageProvider => NativeTopLevel?.StorageProvider
        ?? throw new InvalidOperationException("StorageProvider is not available before visual tree attachment.");

    public IClipboard? Clipboard => NativeTopLevel?.Clipboard;

    public ILauncher Launcher => NativeTopLevel?.Launcher
        ?? throw new InvalidOperationException("Launcher is not available before visual tree attachment.");

    public IFocusManager? FocusManager => NativeTopLevel?.FocusManager;

    public event EventHandler? Opened;
    public event EventHandler? Activated;
    public event EventHandler? Deactivated;
    public event EventHandler<AndroidClosingEventArgs>? Closing;
    public event EventHandler? Closed;
    public event EventHandler<PixelPointEventArgs>? PositionChanged;

    public AndroidWindow()
    {
        Focusable = true;
        IsVisible = false;
    }

    public void Activate() => ModalOverlayHost.Current?.Activate(this);

    public void Hide()
    {
        if (!_open)
        {
            IsVisible = false;
            return;
        }
        _open = false;
        IsVisible = false;
        var handler = ModalCloseHandler;
        ModalCloseHandler = null;
        handler?.Invoke(null);
    }

    public void Show()
    {
        Owner = null;
        _ = ShowModalInternalAsync<object?>(this, modal: false);
    }

    public void Show(AndroidWindow owner)
    {
        Owner = owner;
        _ = ShowModalInternalAsync<object?>(owner, modal: false);
    }

    public Task ShowDialog(AndroidWindow owner) => ShowDialog<object?>(owner);

    public Task<TResult> ShowDialog<TResult>(AndroidWindow owner)
    {
        Owner = owner;
        return ShowModalInternalAsync<TResult>(owner, modal: true);
    }

    private Task<TResult> ShowModalInternalAsync<TResult>(Control owner, bool modal)
    {
        _open = true;
        IsVisible = true;
        return ModalOverlayHost.ShowAsync<TResult>(owner, this, modal);
    }

    protected virtual void OnClosing(AndroidClosingEventArgs e) => Closing?.Invoke(this, e);

    public void Close() => Close(null);

    public void Close(object? dialogResult)
    {
        var args = new AndroidClosingEventArgs();
        OnClosing(args);
        if (args.Cancel) return;

        _open = false;
        var handler = ModalCloseHandler;
        ModalCloseHandler = null;
        handler?.Invoke(dialogResult);
        Closed?.Invoke(this, EventArgs.Empty);
    }

    internal void MarkRootOpened() => _open = true;
    internal void RaiseOpened() => Opened?.Invoke(this, EventArgs.Empty);
    internal void RaiseActive(bool active) => (active ? Activated : Deactivated)?.Invoke(this, EventArgs.Empty);
    internal void RaisePositionChanged(PixelPointEventArgs e) => PositionChanged?.Invoke(this, e);
}

/// <summary>Finds the enclosing <see cref="AndroidWindow"/> (including across popup roots).</summary>
public static class AndroidTopLevel
{
    public static AndroidWindow? GetTopLevel(Visual? visual)
    {
        if (visual == null) return null;
        for (var current = visual as ILogical; current != null; current = current.LogicalParent)
            if (current is AndroidWindow window) return window;

        return visual.FindAncestorOfType<AndroidWindow>(includeSelf: true)
            ?? (Avalonia.Controls.TopLevel.GetTopLevel(visual) == null ? null : ModalOverlayHost.Current?.ActiveWindow);
    }
}
