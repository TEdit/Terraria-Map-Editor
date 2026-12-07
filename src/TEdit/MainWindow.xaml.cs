using System;
using System.Linq;
using System.Reactive.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using ReactiveUI;
using System.Windows.Input;
using System.Collections.Generic;
using System.ComponentModel;
using TEdit.Geometry;
using TEdit.Terraria;
using TEdit.Editor;
using TEdit.Editor.Tools;
using TEdit.ViewModel;
using TEdit.Configuration;
using TEdit.UI;
using TEdit.View.Popups;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Controls;
using Wpf.Ui.Controls;

namespace TEdit;


/// <summary>
/// Interaction logic for MainWindow.xaml
/// </summary>
public partial class MainWindow : FluentWindow
{
    [DllImport("user32.dll")]
    private static extern nint SendMessage(nint hWnd, uint msg, nint wParam, nint lParam);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern nint ExtractIcon(nint hInst, string lpszExeFileName, int nIconIndex);

    private const uint WM_SETICON = 0x0080;
    private const nint ICON_SMALL = 0;
    private const nint ICON_BIG = 1;

    private nint _appIcon;
    private nint _hwnd;

    private readonly Mcp.McpServerService _mcp;
    private bool _mcpShutdown;
    private bool _restoreMaximized;
    private WorldViewModel _vm;
    private ITool _toolBeforePicker;
    private DateTime _pickerKeyDownTime;
    private bool _allowClose;
    private bool _closePromptActive;

    private void SaveDiagnosticsMenuItem_Click(object sender, RoutedEventArgs e) =>
        Services.CrashReportDialog.SaveCurrent(this);

    public MainWindow()
    {
        InitializeComponent();
        DataContext = ViewModelLocator.WorldViewModel;
        _vm = (WorldViewModel)DataContext;
        _mcp = new(_vm, Dispatcher, Mcp.McpServerService.UserDirectory);
        Deactivated += (_, _) => _vm.CompleteManualStroke();
        // A stroke can temporarily change paint options. Save once after closing is accepted.
        Closed += (_, _) => _vm.SavePaintToolPreferences();
        AddHandler(Keyboard.KeyDownEvent, (KeyEventHandler)HandleKeyDownEvent);
        AddHandler(Keyboard.KeyUpEvent, (KeyEventHandler)HandleKeyUpEvent);

        ApplyWindowLaunchMode(UserSettingsService.Current.WindowLaunchMode);
        SizeChanged += MainWindow_SizeChanged;

        // Auto-expand side panel when tab is activated programmatically
        _vm.WhenAnyValue(vm => vm.SelectedTabIndex)
            .Skip(1)  // Skip initial value
            .Subscribe(_ => ExpandSidePanel());

        SourceInitialized += MainWindow_SourceInitialized;
        Loaded += MainWindow_IconFixLoaded;
    }

    private void ApplyWindowLaunchMode(WindowLaunchMode mode)
    {
        switch (mode)
        {
            case WindowLaunchMode.RememberLastPosition:
            case WindowLaunchMode.CenterScreen:
                WindowStartupLocation = WindowStartupLocation.CenterScreen;
                break;
            case WindowLaunchMode.Maximized:
                WindowStartupLocation = WindowStartupLocation.CenterScreen;
                WindowState = WindowState.Maximized;
                break;
            case WindowLaunchMode.Default:
            default:
                // Manual placement — let OS decide
                break;
        }
    }

    private bool _isCompactActivityBar;

    private void MainWindow_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        bool shouldBeCompact = ActualHeight <= 1080;
        if (shouldBeCompact == _isCompactActivityBar) return;
        _isCompactActivityBar = shouldBeCompact;

        if (shouldBeCompact)
        {
            Resources["ActivityBarItemSize"] = 36.0;
            Resources["ActivityBarIconSize"] = 18.0;
            Resources["ActivityBarItemPadding"] = new Thickness(8);
        }
        else
        {
            Resources["ActivityBarItemSize"] = 48.0;
            Resources["ActivityBarIconSize"] = 24.0;
            Resources["ActivityBarItemPadding"] = new Thickness(12);
        }
    }

    private void MainWindow_SourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        if (_hwnd == nint.Zero) return;

        var settings = UserSettingsService.Current;
        if (settings.WindowLaunchMode == WindowLaunchMode.RememberLastPosition &&
            settings.MainWindowBounds is { } savedBounds)
        {
            WindowPlacement.Restore(_hwnd, savedBounds);
            if (savedBounds.IsMaximized)
                WindowState = WindowState.Maximized;
        }

        // Extract the app icon once from the exe resource
        var exePath = Environment.ProcessPath;
        if (exePath != null)
            _appIcon = ExtractIcon(nint.Zero, exePath, 0);
    }

    private void MainWindow_IconFixLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= MainWindow_IconFixLoaded;

        // FluentWindow's Loaded handler removes WS_SYSMENU which clears the taskbar icon.
        // Use BeginInvoke to re-apply after all Loaded handlers have completed.
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (_appIcon != nint.Zero && _hwnd != nint.Zero)
            {
                SendMessage(_hwnd, WM_SETICON, ICON_BIG, _appIcon);
                SendMessage(_hwnd, WM_SETICON, ICON_SMALL, _appIcon);
            }
        });
    }

    async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        // Bring window to front after splash screen closes, then release topmost
        Topmost = true;
        Activate();
        Topmost = false;

        // Initialize snackbar service with UI element
        // Note: DialogService uses WPF-UI MessageBox (separate window) to avoid
        // WPF airspace issues with the DirectX/XNA WorldRenderXna control
        App.SnackbarService.SetSnackbarPresenter(SnackbarPresenter);

        // Show texture loading notice if user hasn't dismissed it
        if (UserSettingsService.Current.ShowTextureLoadingNotice)
        {
            ShowTextureLoadingNotice();
        }

        // Set up navigation delegates for Find sidebar
        _vm.ZoomFocus = ZoomFocus;
        _vm.PanTo = PanTo;
        _vm.GetMapView = () => MapView;
        _vm.ExportSelection = (f, s, p) => MapView?.ExportSelectionToFileAsync(f, s, p) ?? Task.CompletedTask;
        _vm.ExportMapTilesAction = (dir, area, p) => MapView?.ExportTilesToFolderAsync(dir, area, p) ?? Task.CompletedTask;

        await _mcp.ApplyAsync(UserSettingsService.Current.McpServer);
        if (UserSettingsService.Current.Telemetry == -1)
        {
            if (await ShowTelemetryPromptAsync() is bool preference)
                _vm.EnableTelemetry = preference;
        }

        // Complete startup prompts before attempting to open a command-line world.
        if (Application.Current.Properties["OpenFile"] is string filename)
        {
            _vm.LoadWorld(filename);
        }
        else
        {
            Dispatcher.InvokeAsync(() => ShowWorldExplorer(), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        if (WindowState != WindowState.Minimized)
            _restoreMaximized = WindowState == WindowState.Maximized;
    }

    private async void MainWindow_Closing(object sender, CancelEventArgs e)
    {
        if (_vm.IsWorldBusy)
        {
            e.Cancel = true;
            return;
        }
        if (_allowClose || !_vm.HasUnsavedUserChanges)
        {
            if (_mcpShutdown)
            {
                var settings = UserSettingsService.Current;
                if (settings.WindowLaunchMode == WindowLaunchMode.RememberLastPosition &&
                    WindowPlacement.Capture(this) is { } bounds)
                {
                    bool isMaximized = WindowState == WindowState.Maximized ||
                        (WindowState == WindowState.Minimized && _restoreMaximized);
                    settings.MainWindowBounds = bounds with { IsMaximized = isMaximized };
                }
                return;
            }
            e.Cancel = true;
            if (_closePromptActive) return;
            _closePromptActive = true;
            try { await _mcp.ApplyAsync(new()); _mcpShutdown = true; }
            finally { _closePromptActive = false; }
            _ = Dispatcher.BeginInvoke(new Action(Close));
            return;
        }

        e.Cancel = true;
        if (_closePromptActive) return;
        _closePromptActive = true;

        try
        {
            var messageBox = new Wpf.Ui.Controls.MessageBox
            {
                Title = Properties.Language.dialog_unsaved_title,
                Content = Properties.Language.dialog_unsaved_content,
                PrimaryButtonText = Properties.Language.common_save,
                SecondaryButtonText = Properties.Language.dialog_dont_save,
                CloseButtonText = Properties.Language.common_cancel,
                IsPrimaryButtonEnabled = true,
                IsSecondaryButtonEnabled = true,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this
            };

            var result = await messageBox.ShowDialogAsync();
            if (result == Wpf.Ui.Controls.MessageBoxResult.Primary)
            {
                await _vm.SaveBeforeCloseAsync();
                if (_vm.HasUnsavedUserChanges) return;
            }
            else if (result != Wpf.Ui.Controls.MessageBoxResult.Secondary)
            {
                return;
            }

            _allowClose = true;
            // ShowDialogAsync can complete inside the modal dispatcher frame while
            // WPF is still unwinding the original Close call. Defer the second
            // Close until that operation has fully returned.
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(Close));
        }
        finally
        {
            _closePromptActive = false;
        }
    }

    private static async Task<bool?> ShowTelemetryPromptAsync()
    {
        const string privacyUrl = "https://github.com/TEdit/Terraria-Map-Editor/blob/main/PRIVACY.md";

        var textBlock = new System.Windows.Controls.TextBlock { TextWrapping = TextWrapping.Wrap };
        textBlock.Inlines.Add(new System.Windows.Documents.Run(Properties.Language.telemetry_prompt_message));
        textBlock.Inlines.Add(new System.Windows.Documents.LineBreak());
        textBlock.Inlines.Add(new System.Windows.Documents.LineBreak());

        var link = new System.Windows.Documents.Hyperlink(
            new System.Windows.Documents.Run(Properties.Language.telemetry_prompt_link))
        {
            NavigateUri = new Uri(privacyUrl)
        };
        link.RequestNavigate += (_, e) =>
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = e.Uri.AbsoluteUri,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                ErrorLogging.LogException(ex);
            }
            e.Handled = true;
        };
        textBlock.Inlines.Add(link);

        var messageBox = new Wpf.Ui.Controls.MessageBox
        {
            Title = Properties.Language.telemetry_prompt_title,
            Content = textBlock,
            PrimaryButtonText = Properties.Language.common_yes,
            SecondaryButtonText = Properties.Language.common_no,
            IsPrimaryButtonEnabled = true,
            IsSecondaryButtonEnabled = true,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = Application.Current.MainWindow
        };

        var result = await App.DialogService.ShowEditorPromptAsync("error_reporting", messageBox);
        return result switch
        {
            Wpf.Ui.Controls.MessageBoxResult.Primary => true,
            Wpf.Ui.Controls.MessageBoxResult.Secondary => false,
            _ => null,
        };
    }

    private void HandleKeyUpEvent(object sender, KeyEventArgs e)
    {
        // Try new InputService first
        var actions = App.Input.HandleKeyboard(e.Key, e.KeyboardDevice.Modifiers, TEdit.Input.InputScope.Application);
        foreach (var actionId in actions)
        {
            if (HandleKeyUpAction(actionId))
            {
                e.Handled = true;
                return;
            }
        }

        // Fall back to old system for backward compatibility
        var command = App.ShortcutKeys.Get(e);
        if (command == null) return;

        switch (command)
        {
            case "pan":
                _vm.RequestPanCommand.Execute(false).Subscribe();
                break;
        }
    }

    private bool HandleKeyUpAction(string actionId)
    {
        switch (actionId)
        {
            case "nav.pan":
                _vm.RequestPanCommand.Execute(false).Subscribe();
                return true;
            case "tool.picker":
                var held = (DateTime.UtcNow - _pickerKeyDownTime).TotalMilliseconds > _vm.PickerHoldThresholdMs;
                if (held && _toolBeforePicker != null)
                {
                    _vm.SetActiveTool(_toolBeforePicker);
                }
                _toolBeforePicker = null;
                return true;
            default:
                return false;
        }
    }

    private void HandleKeyDownEvent(object sender, KeyEventArgs e)
    {
        if (_vm.IsWorldBusy)
        {
            if (e.Key == Key.Escape) { _vm.CompleteManualStroke(); _vm.WorldOperations.CancelActive(); }
            e.Handled = true;
            return;
        }
        if (!(e.Source is View.WorldRenderXna)) return;

        try
        {
            // Try new InputService first
            // WPF sets e.Key = Key.System when Alt is pressed; the actual key is in e.SystemKey
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            var actions = App.Input.HandleKeyboard(key, e.KeyboardDevice.Modifiers, TEdit.Input.InputScope.Application);
            foreach (var actionId in actions)
            {
                if (HandleKeyDownAction(actionId, e))
                {
                    return;
                }
            }

            // Fall back to old system for backward compatibility
            ScrollEventArgs scrollValue = null;

            var command = App.ShortcutKeys.Get(e.Key, e.KeyboardDevice.Modifiers);
            if (command == null) return;

            switch (command)
            {
                case "copy":
                    if (_vm.CurrentWorld != null && ((ICommand)_vm.CopyCommand).CanExecute(null))
                    {
                        ((ICommand)_vm.CopyCommand).Execute(null);
                        _vm.SelectedTabIndex = (int)SidebarTab.Clipboard;
                    }
                    break;
                case "paste":
                    if (_vm.CurrentWorld != null && ((ICommand)_vm.PasteCommand).CanExecute(null))
                    {
                        ((ICommand)_vm.PasteCommand).Execute(null);
                        _vm.SelectedTabIndex = (int)SidebarTab.Clipboard;
                    }
                    break;
                case "undo":
                    if (_vm.CurrentWorld != null)
                    {
                        ((ICommand)_vm.UndoCommand).Execute(null);
                    }
                    break;
                case "redo":
                    if (_vm.CurrentWorld != null)
                    {
                        ((ICommand)_vm.RedoCommand).Execute(null);
                    }
                    break;
                case "selectall":
                    if (_vm.CurrentWorld != null)
                    {
                        _vm.Selection.IsActive = true;
                        _vm.Selection.SetRectangle(new Vector2Int32(0, 0),
                            new Vector2Int32(_vm.CurrentWorld.TilesWide - 1, _vm.CurrentWorld.TilesHigh - 1));
                    }
                    break;
                case "selectnone":
                    if (_vm.CurrentWorld != null)
                    {
                        _vm.Selection.IsActive = false;
                    }
                    break;
                case "open":
                    if (((ICommand)_vm.OpenCommand).CanExecute(null))
                        ((ICommand)_vm.OpenCommand).Execute(null);
                    break;
                case "save":
                    if (((ICommand)_vm.SaveCommand).CanExecute(null))
                        ((ICommand)_vm.SaveCommand).Execute(null);
                    break;
                case "saveas":
                    if (((ICommand)_vm.SaveAsCommand).CanExecute(null))
                        ((ICommand)_vm.SaveAsCommand).Execute(null);
                    break;
                case "saveasversion":
                    if (((ICommand)_vm.SaveAsVersionCommand).CanExecute(null))
                        ((ICommand)_vm.SaveAsVersionCommand).Execute(null);
                    break;
                case "reloadworld":
                    if (((ICommand)_vm.ReloadCommand).CanExecute(null))
                        ((ICommand)_vm.ReloadCommand).Execute(null);
                    break;
                case "deleteselection":
                    if (((ICommand)_vm.DeleteCommand).CanExecute(null))
                        ((ICommand)_vm.DeleteCommand).Execute(null);
                    break;
                case "resettool":
                    if (_vm.ActiveTool != null)
                    {
                        if (_vm.ActiveTool.Name == "Paste")
                            SetActiveTool("Arrow");
                        else
                            _vm.Selection.IsActive = false;
                    }
                    break;
                case "scrollup":
                    scrollValue = new ScrollEventArgs(TEdit.Editor.ScrollDirection.Up, 10);
                    _vm.RequestScrollCommand.Execute(scrollValue).Subscribe();
                    e.Handled = true;
                    break;
                case "scrollupfast":
                    scrollValue = new ScrollEventArgs(TEdit.Editor.ScrollDirection.Up, 50);
                    _vm.RequestScrollCommand.Execute(scrollValue).Subscribe();
                    e.Handled = true;
                    break;
                case "scrollright":
                    scrollValue = new ScrollEventArgs(TEdit.Editor.ScrollDirection.Right, 10);
                    _vm.RequestScrollCommand.Execute(scrollValue).Subscribe();
                    e.Handled = true;
                    break;
                case "scrollrightfast":
                    scrollValue = new ScrollEventArgs(TEdit.Editor.ScrollDirection.Right, 50);
                    _vm.RequestScrollCommand.Execute(scrollValue).Subscribe();
                    e.Handled = true;
                    break;
                case "scrolldown":
                    scrollValue = new ScrollEventArgs(TEdit.Editor.ScrollDirection.Down, 10);
                    _vm.RequestScrollCommand.Execute(scrollValue).Subscribe();
                    e.Handled = true;
                    break;
                case "scrolldownfast":
                    scrollValue = new ScrollEventArgs(TEdit.Editor.ScrollDirection.Down, 50);
                    _vm.RequestScrollCommand.Execute(scrollValue).Subscribe();
                    e.Handled = true;
                    break;
                case "scrollleft":
                    scrollValue = new ScrollEventArgs(TEdit.Editor.ScrollDirection.Left, 10);
                    _vm.RequestScrollCommand.Execute(scrollValue).Subscribe();
                    e.Handled = true;
                    break;
                case "scrollleftfast":
                    scrollValue = new ScrollEventArgs(TEdit.Editor.ScrollDirection.Left, 50);
                    _vm.RequestScrollCommand.Execute(scrollValue).Subscribe();
                    e.Handled = true;
                    break;
                case "pan":
                    _vm.RequestPanCommand.Execute(true).Subscribe();
                    break;
                case "zoomin":
                    _vm.RequestZoomCommand.Execute(true).Subscribe();
                    break;
                case "zoomout":
                    _vm.RequestZoomCommand.Execute(false).Subscribe();
                    break;
                case "eraser":
                    _vm.TilePicker.IsEraser = !_vm.TilePicker.IsEraser;
                    break;
                case "swap":
                    _vm.TilePicker.Swap(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
                    break;
                case "toggletile":
                    _vm.TilePicker.TileStyleActive = !_vm.TilePicker.TileStyleActive;
                    break;
                case "togglewall":
                    _vm.TilePicker.WallStyleActive = !_vm.TilePicker.WallStyleActive;
                    break;
                default:
                    SetActiveTool(command);
                    break;
            }

        }
        catch (Exception ex)
        {
            ErrorLogging.LogException(ex);
        }
    }

    private bool HandleKeyDownAction(string actionId, KeyEventArgs e)
    {
        ScrollEventArgs scrollValue = null;

        switch (actionId)
        {
            // File operations
            case "file.open":
                if (((ICommand)_vm.OpenCommand).CanExecute(null))
                    ((ICommand)_vm.OpenCommand).Execute(null);
                return true;
            case "file.save":
                if (((ICommand)_vm.SaveCommand).CanExecute(null))
                    ((ICommand)_vm.SaveCommand).Execute(null);
                return true;
            case "file.saveas":
                if (((ICommand)_vm.SaveAsCommand).CanExecute(null))
                    ((ICommand)_vm.SaveAsCommand).Execute(null);
                return true;
            case "file.reload":
                if (((ICommand)_vm.ReloadCommand).CanExecute(null))
                    ((ICommand)_vm.ReloadCommand).Execute(null);
                return true;

            // Editing
            case "edit.copy":
                if (_vm.CurrentWorld != null && ((ICommand)_vm.CopyCommand).CanExecute(null))
                {
                    ((ICommand)_vm.CopyCommand).Execute(null);
                    _vm.SelectedTabIndex = (int)SidebarTab.Clipboard;
                }
                return true;
            case "edit.cut":
                if (_vm.CurrentWorld != null && ((ICommand)_vm.CutCommand).CanExecute(null))
                {
                    ((ICommand)_vm.CutCommand).Execute(null);
                    _vm.SelectedTabIndex = (int)SidebarTab.Clipboard;
                }
                return true;
            case "edit.paste":
                if (_vm.CurrentWorld != null && ((ICommand)_vm.PasteCommand).CanExecute(null))
                {
                    ((ICommand)_vm.PasteCommand).Execute(null);
                    _vm.SelectedTabIndex = (int)SidebarTab.Clipboard;
                }
                return true;
            case "edit.undo":
                if (_vm.CurrentWorld != null)
                    ((ICommand)_vm.UndoCommand).Execute(null);
                return true;
            case "edit.redo":
                if (_vm.CurrentWorld != null)
                    ((ICommand)_vm.RedoCommand).Execute(null);
                return true;

            // Paste layer actions
            case "paste.accept":
                if (_vm.ActiveTool is PasteTool acceptPt && acceptPt.IsFloatingPaste)
                {
                    acceptPt.AcceptPaste();
                    SetActiveTool("Arrow");
                    return true;
                }
                return false;
            case "paste.rotate.cw":
                if (_vm.ActiveTool is PasteTool rotateCwPt && rotateCwPt.IsFloatingPaste)
                {
                    rotateCwPt.RotateCW();
                    return true;
                }
                return false;
            case "paste.rotate.ccw":
                if (_vm.ActiveTool is PasteTool rotateCcwPt && rotateCcwPt.IsFloatingPaste)
                {
                    rotateCcwPt.RotateCCW();
                    return true;
                }
                return false;
            case "paste.flip.h":
                if (_vm.ActiveTool is PasteTool flipHPt && flipHPt.IsFloatingPaste)
                {
                    flipHPt.FlipH();
                    return true;
                }
                return false;
            case "paste.flip.v":
                if (_vm.ActiveTool is PasteTool flipVPt && flipVPt.IsFloatingPaste)
                {
                    flipVPt.FlipV();
                    return true;
                }
                return false;

            // Selection
            case "selection.all":
                if (_vm.CurrentWorld != null)
                {
                    _vm.Selection.IsActive = true;
                    _vm.Selection.SetRectangle(new Vector2Int32(0, 0),
                        new Vector2Int32(_vm.CurrentWorld.TilesWide - 1, _vm.CurrentWorld.TilesHigh - 1));
                }
                return true;
            case "selection.none":
                if (_vm.CurrentWorld != null)
                    _vm.Selection.IsActive = false;
                return true;
            case "selection.delete":
                if (((ICommand)_vm.DeleteCommand).CanExecute(null))
                    ((ICommand)_vm.DeleteCommand).Execute(null);
                return true;

            // Selection movement and resizing
            case "selection.move.up":
            case "selection.move.down":
            case "selection.move.left":
            case "selection.move.right":
            case "selection.move.up.fast":
            case "selection.move.down.fast":
            case "selection.move.left.fast":
            case "selection.move.right.fast":
            case "selection.resize.up":
            case "selection.resize.down":
            case "selection.resize.left":
            case "selection.resize.right":
            case "selection.resize.up.fast":
            case "selection.resize.down.fast":
            case "selection.resize.left.fast":
            case "selection.resize.right.fast":
                if (_vm.ActiveTool?.Name != "Selection" || !_vm.Selection.IsActive || _vm.CurrentWorld == null)
                    return false;

                {
                    var area = _vm.Selection.SelectionArea;
                    bool fast = actionId.EndsWith(".fast");
                    int step = fast ? 5 : 1;
                    // Strip ".fast" suffix for direction parsing
                    string baseAction = fast ? actionId[..^5] : actionId;

                    if (baseAction.StartsWith("selection.move."))
                    {
                        int dx = baseAction == "selection.move.left" ? -step : baseAction == "selection.move.right" ? step : 0;
                        int dy = baseAction == "selection.move.up" ? -step : baseAction == "selection.move.down" ? step : 0;
                        area.Offset(dx, dy);
                        area.X = Math.Max(0, Math.Min(area.X, _vm.CurrentWorld.TilesWide - area.Width));
                        area.Y = Math.Max(0, Math.Min(area.Y, _vm.CurrentWorld.TilesHigh - area.Height));
                    }
                    else
                    {
                        int dw = baseAction == "selection.resize.right" ? step : baseAction == "selection.resize.left" ? -step : 0;
                        int dh = baseAction == "selection.resize.down" ? step : baseAction == "selection.resize.up" ? -step : 0;
                        area.Width = Math.Max(1, Math.Min(area.Width + dw, _vm.CurrentWorld.TilesWide - area.X));
                        area.Height = Math.Max(1, Math.Min(area.Height + dh, _vm.CurrentWorld.TilesHigh - area.Y));
                    }
                    _vm.Selection.SelectionArea = area;
                }
                e.Handled = true;
                return true;

            // Navigation
            case "nav.scroll.up":
                scrollValue = new ScrollEventArgs(TEdit.Editor.ScrollDirection.Up, 10);
                _vm.RequestScrollCommand.Execute(scrollValue).Subscribe();
                e.Handled = true;
                return true;
            case "nav.scroll.down":
                scrollValue = new ScrollEventArgs(TEdit.Editor.ScrollDirection.Down, 10);
                _vm.RequestScrollCommand.Execute(scrollValue).Subscribe();
                e.Handled = true;
                return true;
            case "nav.scroll.left":
                scrollValue = new ScrollEventArgs(TEdit.Editor.ScrollDirection.Left, 10);
                _vm.RequestScrollCommand.Execute(scrollValue).Subscribe();
                e.Handled = true;
                return true;
            case "nav.scroll.right":
                scrollValue = new ScrollEventArgs(TEdit.Editor.ScrollDirection.Right, 10);
                _vm.RequestScrollCommand.Execute(scrollValue).Subscribe();
                e.Handled = true;
                return true;
            case "nav.scroll.up.fast":
                scrollValue = new ScrollEventArgs(TEdit.Editor.ScrollDirection.Up, 50);
                _vm.RequestScrollCommand.Execute(scrollValue).Subscribe();
                e.Handled = true;
                return true;
            case "nav.scroll.down.fast":
                scrollValue = new ScrollEventArgs(TEdit.Editor.ScrollDirection.Down, 50);
                _vm.RequestScrollCommand.Execute(scrollValue).Subscribe();
                e.Handled = true;
                return true;
            case "nav.scroll.left.fast":
                scrollValue = new ScrollEventArgs(TEdit.Editor.ScrollDirection.Left, 50);
                _vm.RequestScrollCommand.Execute(scrollValue).Subscribe();
                e.Handled = true;
                return true;
            case "nav.scroll.right.fast":
                scrollValue = new ScrollEventArgs(TEdit.Editor.ScrollDirection.Right, 50);
                _vm.RequestScrollCommand.Execute(scrollValue).Subscribe();
                e.Handled = true;
                return true;
            case "nav.pan":
                _vm.RequestPanCommand.Execute(true).Subscribe();
                return true;
            case "nav.zoom.in":
                _vm.RequestZoomCommand.Execute(true).Subscribe();
                return true;
            case "nav.zoom.out":
                _vm.RequestZoomCommand.Execute(false).Subscribe();
                return true;
            case "nav.reset":
                // Clear wire trace highlight if active
                if (_vm.WireTraceHighlight != null)
                {
                    _vm.ClearWireTrace();
                    return true;
                }
                // CAD wire mode: first Escape cancels anchor, second Escape exits mode
                if (_vm.ActiveTool is PencilTool cadPt && cadPt.IsCadWireMode)
                {
                    if (cadPt.HasCadPreview)
                        cadPt.CancelCadWire();
                    else
                    {
                        cadPt.ExitCadWireMode();
                        UpdateDrawingModeText();
                    }
                    return true;
                }
                if (_vm.ActiveTool is BrushToolBase cadBt && cadBt.IsCadWireMode)
                {
                    if (cadBt.HasCadPreview)
                        cadBt.CancelCadWire();
                    else
                    {
                        cadBt.ExitCadWireMode();
                        UpdateDrawingModeText();
                    }
                    return true;
                }
                if (_vm.ActiveTool != null)
                {
                    if (_vm.ActiveTool is PasteTool escapePt && escapePt.IsFloatingPaste)
                    {
                        escapePt.CancelPaste();
                        _vm.Clipboard.Buffer = null;
                        SetActiveTool("Arrow");
                    }
                    else if (_vm.ActiveTool.Name == "Paste")
                    {
                        SetActiveTool("Arrow");
                    }
                    else
                    {
                        _vm.Selection.IsActive = false;
                    }
                }
                return true;

            // Tools
            case "tool.arrow":
                SetActiveTool("Arrow");
                return true;
            case "tool.brush":
                SetActiveTool("Brush");
                return true;
            case "tool.pencil":
                SetActiveTool("Pencil");
                return true;
            case "tool.fill":
                SetActiveTool("Fill");
                return true;
            case "tool.picker":
                if (!e.IsRepeat)
                {
                    _toolBeforePicker = _vm.ActiveTool?.Name == "Picker" ? null : _vm.ActiveTool;
                    _pickerKeyDownTime = DateTime.UtcNow;
                    SetActiveTool("Picker");
                }
                return true;
            case "tool.point":
                SetActiveTool("Point");
                return true;
            case "tool.selection":
                SetActiveTool("Selection");
                return true;
            case "tool.sprite":
                SetActiveTool("Sprite2");
                return true;
            case "tool.hammer":
                SetActiveTool("Hammer");
                return true;
            case "tool.morph":
                SetActiveTool("Morph");
                return true;

            // CAD wire routing (Pencil = single wire, Brush = bus)
            case "editor.wire.modecycle":
                if (_vm.ActiveTool is PencilTool modeCyclePt)
                {
                    modeCyclePt.CycleWireMode();
                    UpdateDrawingModeText();
                    _vm.NotifyWireModeChanged();
                    return true;
                }
                if (_vm.ActiveTool is BrushToolBase modeCycleBt)
                {
                    modeCycleBt.CycleWireMode();
                    UpdateDrawingModeText();
                    _vm.NotifyWireModeChanged();
                    return true;
                }
                return false;
            case "editor.wire.togglehv":
                if (_vm.ActiveTool is PencilTool hvTogglePt && hvTogglePt.IsCadWireMode)
                {
                    hvTogglePt.ToggleVerticalFirst();
                    UpdateDrawingModeText();
                    _vm.NotifyWireModeChanged();
                    return true;
                }
                if (_vm.ActiveTool is BrushToolBase hvToggleBt && hvToggleBt.IsCadWireMode)
                {
                    hvToggleBt.ToggleVerticalFirst();
                    UpdateDrawingModeText();
                    _vm.NotifyWireModeChanged();
                    return true;
                }
                return false;

            // Wire color toggles (always active)
            case "editor.wire.color1":
                _vm.TilePicker.RedWireActive = !_vm.TilePicker.RedWireActive;
                return true;
            case "editor.wire.color2":
                _vm.TilePicker.BlueWireActive = !_vm.TilePicker.BlueWireActive;
                return true;
            case "editor.wire.color3":
                _vm.TilePicker.GreenWireActive = !_vm.TilePicker.GreenWireActive;
                return true;
            case "editor.wire.color4":
                _vm.TilePicker.YellowWireActive = !_vm.TilePicker.YellowWireActive;
                return true;

            // Toggles
            case "toggle.eraser":
                _vm.TilePicker.IsEraser = !_vm.TilePicker.IsEraser;
                return true;
            case "toggle.swap":
                _vm.TilePicker.Swap(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
                return true;
            case "toggle.tile":
                _vm.TilePicker.TileStyleActive = !_vm.TilePicker.TileStyleActive;
                return true;
            case "toggle.wall":
                _vm.TilePicker.WallStyleActive = !_vm.TilePicker.WallStyleActive;
                return true;

            default:
                return false;
        }
    }

    private void SetActiveTool(string toolName)
    {
        var tool = _vm.Tools.FirstOrDefault(t => string.Equals(t.Name, toolName, StringComparison.OrdinalIgnoreCase));
        if (tool != null)
        {
            _vm.SetActiveTool(tool);
            UpdateDrawingModeText();
        }
    }

    private void UpdateDrawingModeText()
    {
        TEdit.Geometry.WireRoutingMode? routingMode = null;
        bool? verticalFirstOverride = null;
        string toolLabel = null;

        if (_vm.ActiveTool is PencilTool pt && pt.IsCadWireMode)
        {
            routingMode = pt.CadRoutingMode;
            verticalFirstOverride = pt.CadVerticalFirstOverride;
            toolLabel = "";
        }
        else if (_vm.ActiveTool is BrushToolBase bt && bt.IsCadWireMode)
        {
            routingMode = bt.CadRoutingMode;
            verticalFirstOverride = bt.CadVerticalFirstOverride;
            toolLabel = "Bus ";
        }

        if (routingMode != null)
        {
            var paintMode = _vm.TilePicker.PaintMode;
            var modePrefix = paintMode switch
            {
                PaintMode.Wire => "",
                _ => paintMode.ToString() + " "
            };
            var mode = routingMode switch
            {
                TEdit.Geometry.WireRoutingMode.Elbow90 => Properties.Language.drawing_mode_wire90,
                TEdit.Geometry.WireRoutingMode.Miter45 => Properties.Language.drawing_mode_wire45,
                _ => "Wire"
            };
            var dir = verticalFirstOverride switch
            {
                false => " \u2192",  // → horizontal-first
                true => " \u2193",   // ↓ vertical-first
                null => " \u2194"    // ↔ auto-detect
            };
            _vm.DrawingModeText = toolLabel + modePrefix + mode + dir;
        }
        else
        {
            _vm.DrawingModeText = "";
        }
    }

    public void ZoomFocus(int x, int y)
    {
        if (MapView != null)
        {
            MapView.ZoomFocus(x, y);
        }
    }

    public void PanTo(int x, int y)
    {
        if (MapView != null)
        {
            MapView.CenterOnTile(x, y);
        }
    }

    private void Image_MouseDown(object sender, MouseButtonEventArgs e)
    {
        var image = sender as System.Windows.Controls.Image;

        if (image == null) return;

        var clickLocation = e.GetPosition(image);
        var mapPointX = (int)(clickLocation.X * (TEdit.Render.RenderMiniMap.Resolution));
        var mapPointY = (int)(clickLocation.Y * (TEdit.Render.RenderMiniMap.Resolution));

        this.MapView.ZoomFocus(mapPointX, mapPointY);
    }

    private void WorldFileDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);

            string filelocation = Path.GetFullPath(files[0]);

            _vm.LoadWorld(filelocation);
        }
    }

    private void TextBox_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        using var operation = _vm.BeginWorldOperation("Edit tile frames");
        if (operation == null) return;
        // Check if the left mouse button was clicked
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            // Prevent the default focus behavior on click
            e.Handled = true;

            // Ensure the selection area is active.
            if (!_vm.Selection.IsActive)
                return;

            // Build the list of tile positions per the selection area.
            List<Vector2Int32> positions = new();
            for (int x = _vm.Selection.SelectionArea.Left; x < _vm.Selection.SelectionArea.Right; x++)
            {
                for (int y = _vm.Selection.SelectionArea.Top; y < _vm.Selection.SelectionArea.Bottom; y++)
                {
                    positions.Add(new Vector2Int32(x, y));
                }
            }

            // Clear the selection for better viewing.
            _vm.Selection.SetRectangle(new Vector2Int32(0, 0), new Vector2Int32(0, 0));

            // Pass the tile positions onto the new controller.
            UVEditorWindow uvEditorWindow = new(positions, _vm);
            uvEditorWindow.Owner = this;
            uvEditorWindow.ShowDialog();
        }
    }

    private void SettingsMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var settingsWindow = new SettingsWindow(_vm, _mcp);
        settingsWindow.Owner = this;
        settingsWindow.ShowDialog();
    }

    private void AboutMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var aboutWindow = new AboutWindow();
        aboutWindow.Owner = this;
        aboutWindow.ShowDialog();
    }

    private void ShowWorldExplorer()
    {
        var explorerWindow = new WorldExplorerWindow(_vm);
        explorerWindow.Owner = this;
        explorerWindow.ShowDialog();
    }


    private GridLength _previousSidePanelWidth = new GridLength(440);
    private bool _isSidePanelCollapsed = false;
    private int _lastSelectedTabIndex = 0;

    private void ExpandSidePanel()
    {
        if (!_isSidePanelCollapsed)
            return;

        var sidePanelColumn = SidePanelColumn;
        sidePanelColumn.Width = _previousSidePanelWidth;
        sidePanelColumn.MinWidth = 200;
        SidePanelSplitter.IsEnabled = true;
        _isSidePanelCollapsed = false;
    }

    private void CollapseSidePanel()
    {
        if (_isSidePanelCollapsed)
            return;

        var sidePanelColumn = SidePanelColumn;
        _previousSidePanelWidth = sidePanelColumn.Width;
        sidePanelColumn.Width = new GridLength(50);
        sidePanelColumn.MinWidth = 50;
        SidePanelSplitter.IsEnabled = false;
        _isSidePanelCollapsed = true;
    }

    private void ShowTextureLoadingNotice()
    {
        var panel = new System.Windows.Controls.StackPanel();
        panel.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = Properties.Language.texture_loading_message,
            TextWrapping = TextWrapping.Wrap
        });

        var checkbox = new System.Windows.Controls.CheckBox
        {
            Content = Properties.Language.texture_loading_do_not_show,
            Margin = new Thickness(0, 8, 0, 0)
        };
        checkbox.Checked += (_, _) => UserSettingsService.Current.ShowTextureLoadingNotice = false;
        checkbox.Unchecked += (_, _) => UserSettingsService.Current.ShowTextureLoadingNotice = true;
        panel.Children.Add(checkbox);

        App.SnackbarService.ShowContent(
            Properties.Language.texture_loading_title,
            panel,
            Wpf.Ui.Controls.ControlAppearance.Success,
            Wpf.Ui.Controls.SymbolRegular.Empty,
            TimeSpan.FromSeconds(30));
    }

    private void SidePanelTabs_PreviewMouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        // Find if a TabItem was clicked
        var clickedElement = e.OriginalSource as DependencyObject;
        while (clickedElement != null && clickedElement is not TabItem)
            clickedElement = System.Windows.Media.VisualTreeHelper.GetParent(clickedElement);

        if (clickedElement is not TabItem clickedTab)
            return;

        int clickedIndex = SidePanelTabs.Items.IndexOf(clickedTab);
        if (clickedIndex < 0)
            return;

        if (_isSidePanelCollapsed)
        {
            ExpandSidePanel();
        }
        else if (clickedIndex == SidePanelTabs.SelectedIndex)
        {
            CollapseSidePanel();
            e.Handled = true; // prevent tab from re-selecting
        }

        _lastSelectedTabIndex = clickedIndex;
    }
}
