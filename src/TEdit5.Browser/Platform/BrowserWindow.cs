using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.LogicalTree;
using Avalonia.Threading;

namespace TEdit5.Platform;

public sealed class BrowserClosingEventArgs : CancelEventArgs
{
    public WindowCloseReason CloseReason => WindowCloseReason.WindowClosing;
}

/// <summary>Reports the page as the only screen.</summary>
public sealed class BrowserScreens
{
    public sealed record Screen(PixelRect WorkingArea, double Scaling);

    public Screen? ScreenFromWindow(BrowserWindow window) => WindowHost.Current is not { } host ? null :
        new(PixelRect.FromRect(new Rect(host.Bounds.Size), window.RenderScaling), window.RenderScaling);
}

/// <summary>The part of Avalonia's Window that the editor uses, hosted as an overlay in <see cref="WindowHost"/>.</summary>
public class BrowserWindow : ContentControl
{
    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<BrowserWindow, string?>(nameof(Title));

    private TaskCompletionSource? _closed;
    private object? _result;
    private bool _open;

    protected override Type StyleKeyOverride => typeof(ContentControl);

    public string? Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    // Accepted from shared markup and ignored: the page owns its icon, position and decorations.
    public object? Icon { get; set; }
    public WindowStartupLocation WindowStartupLocation { get; set; }
    public bool ShowInTaskbar { get; set; }
    public bool Topmost { get; set; }
    public bool CanMinimize { get; set; }
    public bool CanMaximize { get; set; }

    public bool CanResize { get; set; } = true;
    public SizeToContent SizeToContent { get; set; }
    public BrowserWindow? Owner { get; private set; }
    public bool IsActive => _open && WindowHost.Current?.Active == this;
    public Size ClientSize => Bounds.Size;
    public double RenderScaling => WindowHost.Current?.Root?.RenderScaling ?? 1;
    public BrowserStorage StorageProvider => new(this);
    public BrowserScreens Screens { get; } = new();
    public BrowserLauncher Launcher { get; } = new();
    public IClipboard? Clipboard => WindowHost.Current?.Root?.Clipboard;
    public IFocusManager? FocusManager => WindowHost.Current?.Root?.FocusManager;

    public event EventHandler? Opened;
    public event EventHandler? Activated;
    public event EventHandler? Deactivated;
    public event EventHandler<BrowserClosingEventArgs>? Closing;
    public event EventHandler? Closed;

    public BrowserWindow()
    {
        Focusable = true;
        // As on the desktop, a window is invisible until it is shown.
        IsVisible = false;
    }

    public void Show() => Open(null, modal: false);
    public void Show(BrowserWindow owner) => Open(owner, modal: false);
    public Task ShowDialog(BrowserWindow owner) => ShowDialog<object?>(owner);

    public async Task<T> ShowDialog<T>(BrowserWindow owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var closed = Open(owner, modal: true);
        await closed;
        return _result is T value ? value : default!;
    }

    private Task Open(BrowserWindow? owner, bool modal)
    {
        if (_open) throw new InvalidOperationException("The window is already open.");
        var host = WindowHost.Current ?? throw new InvalidOperationException("The page is not ready.");
        Owner = owner;
        _open = true;
        _result = null;
        _closed = new TaskCompletionSource();
        IsVisible = true;
        host.Add(this, modal);
        // Desktop windows raise Opened after their first layout.
        Dispatcher.UIThread.Post(() =>
        {
            if (!_open) return;
            if (!IsKeyboardFocusWithin) Focus();
            OnOpened(EventArgs.Empty);
        }, DispatcherPriority.Loaded);
        return _closed.Task;
    }

    public void Close() => Close(null);

    public void Close(object? result)
    {
        if (!_open) return;
        var args = new BrowserClosingEventArgs();
        OnClosing(args);
        if (args.Cancel || !_open) return;
        _result = result;
        Leave();
        OnClosed(EventArgs.Empty);
        _closed?.TrySetResult();
    }

    /// <summary>Removes the window but keeps its state, so that it can be shown again.</summary>
    public void Hide()
    {
        if (!_open) return;
        Leave();
        _closed?.TrySetResult();
    }

    private void Leave()
    {
        _open = false;
        WindowHost.Current?.Remove(this);
        IsVisible = false;
    }

    public void Activate() => WindowHost.Current?.Activate(this);

    internal void RaiseActive(bool active) => (active ? Activated : Deactivated)?.Invoke(this, EventArgs.Empty);
    protected virtual void OnOpened(EventArgs e) => Opened?.Invoke(this, e);
    protected virtual void OnClosing(BrowserClosingEventArgs e) => Closing?.Invoke(this, e);
    protected virtual void OnClosed(EventArgs e) => Closed?.Invoke(this, e);
}

/// <summary>Finds the overlay window that owns a control, including controls inside its popups.</summary>
public static class BrowserTopLevel
{
    public static BrowserWindow? GetTopLevel(Visual? visual)
    {
        if (visual == null) return null;
        for (var current = visual as ILogical; current != null; current = current.LogicalParent)
            if (current is BrowserWindow window) return window;
        return Avalonia.VisualTree.VisualExtensions.FindAncestorOfType<BrowserWindow>(visual, includeSelf: true)
            // Detached controls have no top level. Popup content is attached to the page itself.
            ?? (Avalonia.Controls.TopLevel.GetTopLevel(visual) == null ? null : WindowHost.Current?.Active);
    }
}
