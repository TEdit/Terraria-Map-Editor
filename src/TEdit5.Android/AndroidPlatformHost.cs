using TEdit.Editor.Session;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Android.Content;
using Android.Content.PM;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TEdit.Editor.Plugins;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit5.Android.Controls;
using TEdit5.Android.Services;
using TEdit5.Platform;
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit5.Views;
using TEdit5.Views.Inspect;
using AndroidUri = Android.Net.Uri;

namespace TEdit5.Android;

/// <summary>
/// Android platform overrides for upstream TEdit5.
/// Handles Shizuku Android/data Terraria world access, SAF fallback, stream-backed PNG export,
/// display cutout / IME safe-area insets, floating minimap, and 2-column scrollable tool rail.
/// </summary>
public sealed class AndroidPlatformHost(Context context) : DesktopPlatformHost
{
    private sealed record OpenedRemoteBaseline(
        string RemotePath,
        (long SizeBytes, long ModifiedEpochSeconds)? WorldStat,
        (long SizeBytes, long ModifiedEpochSeconds)? SidecarStat);

    private readonly Dictionary<string, IStorageFile> _safFiles = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _shizukuPaths = new(StringComparer.Ordinal);
    private readonly Dictionary<string, OpenedRemoteBaseline> _openedBaselines = new(StringComparer.Ordinal);
    private string? _activeBaselinePath;
    private readonly object _pathsGate = new();
    private string _shizukuDisplayFolder = Language.android_shizuku_no_worlds;
    private AndroidRecoveryService? _recovery;
    private static Thickness _latestSafeArea;
    private static WeakReference<MainWindow>? _mainWindow;
    private static WeakReference<AndroidPlatformHost>? _activeHost;
    private static bool _sliderHandlerRegistered;

    private string AppFilesDir =>
        context.FilesDir?.AbsolutePath ?? context.CacheDir?.AbsolutePath ?? Path.GetTempPath();

    private string SafBackupsDir
    {
        get
        {
            var dir = Path.Combine(AppFilesDir, "saf_backups");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    private static readonly FilePickerFileType WorldFileType = new(Language.dialog_open_world_file)
    {
        Patterns = ["*.wld"],
        MimeTypes = ["application/octet-stream", "*/*"]
    };

    private string WorldsWorkingDir
    {
        get
        {
            var baseDir = context.FilesDir?.AbsolutePath ?? context.CacheDir?.AbsolutePath ?? Path.GetTempPath();
            var dir = Path.Combine(baseDir, "worlds");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    private string ShizukuMirrorDir
    {
        get
        {
            var baseDir = context.FilesDir?.AbsolutePath ?? context.CacheDir?.AbsolutePath ?? Path.GetTempPath();
            var dir = Path.Combine(baseDir, "shizuku_mirror");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    private string ShizukuManifestPath
    {
        get
        {
            var baseDir = context.FilesDir?.AbsolutePath ?? context.CacheDir?.AbsolutePath ?? Path.GetTempPath();
            return Path.Combine(baseDir, "shizuku_manifest.json");
        }
    }

    private string TempExportDir
    {
        get
        {
            var baseDir = context.CacheDir?.AbsolutePath ?? Path.GetTempPath();
            var dir = Path.Combine(baseDir, "exports");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public void ScheduleStartupCleanup()
    {
        _ = Task.Run(() =>
        {
            var cutoff = DateTime.UtcNow - TimeSpan.FromHours(24);
            var protectedPaths = new HashSet<string>(StringComparer.Ordinal);
            lock (_pathsGate)
            {
                foreach (var p in _safFiles.Keys) protectedPaths.Add(Path.GetFullPath(p));
            }

            foreach (var dir in new[] { WorldsWorkingDir, TempExportDir })
            {
                try
                {
                    if (!Directory.Exists(dir)) continue;
                    foreach (var file in Directory.EnumerateFiles(dir))
                    {
                        try
                        {
                            if (protectedPaths.Contains(Path.GetFullPath(file))) continue;
                            var info = new FileInfo(file);
                            if (info.LastWriteTimeUtc < cutoff)
                                info.Delete();
                        }
                        catch { }
                    }
                }
                catch { }
            }

            // Prune SAF local backups older than 7 days or exceeding 128 MB total.
            try
            {
                if (Directory.Exists(SafBackupsDir))
                {
                    var bakCutoff = DateTime.UtcNow - TimeSpan.FromDays(7);
                    var files = Directory.EnumerateFiles(SafBackupsDir, "*.bak")
                        .Select(p => new FileInfo(p))
                        .OrderByDescending(f => f.LastWriteTimeUtc)
                        .ToList();
                    long totalBytes = 0;
                    const long MaxBackupBytes = 128L * 1024 * 1024;
                    foreach (var f in files)
                    {
                        totalBytes += f.Length;
                        if (f.LastWriteTimeUtc < bakCutoff || totalBytes > MaxBackupBytes)
                        {
                            try { f.Delete(); } catch { }
                        }
                    }
                }
            }
            catch { }
        });
    }

    public static bool TryCancelActivePaste()
    {
        if (_mainWindow?.TryGetTarget(out var win) == true &&
            win.DataContext is MainWindowViewModel { SelectedDocument.Paste: { } paste })
        {
            paste.Cancel();
            return true;
        }
        return false;
    }

    public static bool HasUnsavedChanges
    {
        get
        {
            if (_mainWindow?.TryGetTarget(out var win) != true || win is not { DataContext: MainWindowViewModel vm })
                return false;
            return vm.SelectedDocument?.IsModified == true || vm.HasUnsavedPanelChanges?.Invoke() == true;
        }
    }

    public static async Task<bool> ConfirmExitAsync()
    {
        if (_mainWindow?.TryGetTarget(out var win) != true || win is not { DataContext: MainWindowViewModel vm })
            return true;
        if (!vm.IsIdle) return false;

        vm.ToolSelection.FinishGesture();

        if (vm.SelectedDocument is { IsModified: true } doc)
        {
            int answer = await DialogService.ShowAsync(
                win,
                Language.dialog_unsaved_title,
                Language.dialog_unsaved_content,
                Language.common_save,
                Language.dialog_dont_save,
                Language.common_cancel);
            if (answer == 2 || answer < 0) return false;
            if (answer == 0)
            {
                var (_, saved) = await PlatformHost.Current.TrySaveWorldAsync(win, doc, saveAs: false, target: null);
                if (!saved) return false;
            }
        }
        else if (vm.HasUnsavedPanelChanges?.Invoke() == true)
        {
            int answer = await DialogService.ShowAsync(
                win,
                Language.dialog_unsaved_title,
                Language.dialog_unsaved_content,
                Language.dialog_dont_save,
                Language.common_cancel);
            if (answer != 0) return false;
        }

        return true;
    }

    public static void UpdateSafeAreaInsets(Thickness insets)
    {
        if (_latestSafeArea == insets) return;
        _latestSafeArea = insets;
        Dispatcher.UIThread.Post(() =>
        {
            ModalOverlayHost.Current?.SetSafeAreaPadding(_latestSafeArea);
        });
    }

    public static void OnAppPaused()
    {
        FlushState();
        SkiaWorldRenderBox.ActiveViewport?.ReleaseFrameSurface();
        if (_activeHost?.TryGetTarget(out var host) == true)
            host._recovery?.OnAppPaused();
    }

    public static void OnCleanExit()
    {
        if (_activeHost?.TryGetTarget(out var host) == true)
            host._recovery?.ClearSession();
        FlushState();
    }

    public static void FlushState()
    {
        if (_mainWindow?.TryGetTarget(out var win) != true || win.DataContext is not MainWindowViewModel vm)
            return;

        void DoFlush()
        {
            try
            {
                vm.SelectedDocument?.SaveCamera?.Invoke();
                vm.ToolSelection.CapturePreferences(vm.Preferences);
                vm.Preferences.Save();
                vm.Preferences.WorldViews.Flush();
            }
            catch { }
        }

        if (Dispatcher.UIThread.CheckAccess()) DoFlush();
        else Dispatcher.UIThread.Post(DoFlush);
    }

    public override bool IsMobile => true;

    public override Control CreateWorldViewport() => new SkiaWorldRenderBox();

    public override void ConfigureApplication(App app)
    {
        // Load mobile-only style overrides without changing desktop XAML.
        app.Styles.Add(new StyleInclude(new Uri("avares://TEdit5.Android/Overrides/AndroidOverrides.axaml"))
        {
            Source = new Uri("avares://TEdit5.Android/Overrides/AndroidOverrides.axaml")
        });

        if (!_sliderHandlerRegistered)
        {
            _sliderHandlerRegistered = true;
            Avalonia.Input.InputElement.PointerPressedEvent.AddClassHandler<Slider>(
                (_, e) =>
                {
                    // Prevent accidental track tap/scroll touches from jumping the slider thumb;
                    // users drag the Thumb directly while ScrollViewer still scrolls normally.
                    if ((e.Source as Visual)?.FindAncestorOfType<Thumb>(includeSelf: true) == null)
                        e.Handled = true;
                },
                Avalonia.Interactivity.RoutingStrategies.Tunnel);
        }
    }

    public override void CustomizeMainWindow(MainWindow window)
    {
        _mainWindow = new WeakReference<MainWindow>(window);
        _activeHost = new WeakReference<AndroidPlatformHost>(this);
        window.Classes.Add("mobile");

        window.Width = double.NaN;
        window.Height = double.NaN;
        window.MinWidth = 0;
        window.MinHeight = 0;

        window.AttachedToVisualTree += (_, _) =>
        {
            ModalOverlayHost.Current?.SetSafeAreaPadding(_latestSafeArea);
        };

        if (window.DataContext is MainWindowViewModel vm)
        {
            _recovery ??= new AndroidRecoveryService(AppFilesDir);
            _recovery.Attach(window, vm, localPath =>
            {
                if (localPath == null) return null;
                lock (_pathsGate)
                    return _shizukuPaths.TryGetValue(localPath, out var remote) ? remote : null;
            });

            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is null or "" or nameof(MainWindowViewModel.SelectedDocument))
                    SyncOpenedBaselineForCurrentDocument(vm.SelectedDocument);
            };
            SyncOpenedBaselineForCurrentDocument(vm.SelectedDocument);

            if (!vm.Sidebar.IsCollapsed)
                vm.Sidebar.Click(vm.Sidebar.Selected);

            double? savedMinWidth = null;
            GridLength? savedWidth = null;
            void ClampSidebarForNarrowScreens()
            {
                if (vm.Sidebar.IsCollapsed) return;
                if (window.FindControl<Grid>("Workspace") is not { ColumnDefinitions.Count: >= 3 } ws) return;
                var col = ws.ColumnDefinitions[2];
                double w = window.Bounds.Width;
                if (w > 120 && w < 720)
                {
                    savedMinWidth ??= col.MinWidth;
                    savedWidth ??= col.Width;
                    double maxPanel = Math.Max(220, w * 0.65);
                    col.MinWidth = Math.Min(savedMinWidth.Value, maxPanel);
                    if (col.Width.IsAbsolute)
                        col.Width = new GridLength(Math.Min(col.Width.Value, maxPanel));
                }
                else if (w >= 720 && savedMinWidth.HasValue)
                {
                    col.MinWidth = savedMinWidth.Value;
                    if (savedWidth.HasValue) col.Width = savedWidth.Value;
                    savedMinWidth = null;
                    savedWidth = null;
                }
            }

            vm.Sidebar.Changed += () => Dispatcher.UIThread.Post(ClampSidebarForNarrowScreens);
            window.SizeChanged += (_, _) => ClampSidebarForNarrowScreens();

            AttachTouchActionBar(window, vm);
        }

        ConvertMinimapToFloatingOverlay(window);
        MakeLeftToolRailScrollable(window);
        HideTopBarSponsorLinks(window);
        MakeSelectionToolsHorizontal(window);
        window.RemoveDesktopCommands();
    }

    private static void HideTopBarSponsorLinks(MainWindow window)
    {
        foreach (var sponsor in window.GetLogicalDescendants().OfType<SponsorLinks>())
            sponsor.IsVisible = false;
    }

    private static void MakeSelectionToolsHorizontal(MainWindow window)
    {
        foreach (var strip in window.GetLogicalDescendants().OfType<TEdit5.Views.Tools.ContextStripView>())
        {
            if (strip.FindControl<StackPanel>("SelectionTools") is { } selectionTools)
            {
                selectionTools.Orientation = Avalonia.Layout.Orientation.Horizontal;
                selectionTools.Spacing = 4;
                selectionTools.Margin = new Thickness(2, 0);
            }
        }
    }

    private static void AttachTouchActionBar(MainWindow window, MainWindowViewModel vm)
    {
        var gameHost = window.FindControl<Control>("GameHost");
        if (gameHost?.Parent is not Panel viewportContainer)
            return;

        var bar = new TouchActionBar(vm);
        Grid.SetColumn(bar, 0);
        Grid.SetRow(bar, 0);
        viewportContainer.Children.Add(bar);
    }

    public override Control WrapMainWindow(MainWindow window) => new ModalOverlayHost(window);

    private static void ConvertMinimapToFloatingOverlay(MainWindow window)
    {
        var minimapHost = window.FindControl<Border>("MinimapHost");
        var gameHost = window.FindControl<Control>("GameHost");
        var mainMenu = window.FindControl<Control>("MainMenu");
        if (minimapHost == null || gameHost?.Parent is not Panel viewportContainer)
            return;

        if (minimapHost.Parent is Panel oldParent)
            oldParent.Children.Remove(minimapHost);

        minimapHost.Width = 176;
        minimapHost.Height = 82;
        minimapHost.HorizontalAlignment = HorizontalAlignment.Right;
        minimapHost.VerticalAlignment = VerticalAlignment.Top;
        minimapHost.Margin = new Thickness(8);
        minimapHost.CornerRadius = new CornerRadius(6);
        minimapHost.Opacity = 0.92;
        minimapHost.IsVisible = false;
        Grid.SetColumn(minimapHost, 0);
        Grid.SetRow(minimapHost, 0);
        viewportContainer.Children.Add(minimapHost);

        window.SizeChanged += (_, _) =>
        {
            minimapHost.Width = 176;
            minimapHost.Height = 82;
        };

        if (mainMenu?.Parent is DockPanel topBar)
        {
            var toggle = new Avalonia.Controls.Primitives.ToggleButton
            {
                Content = Language.android_minimap,
                IsChecked = false,
                FontSize = 12,
                Padding = new Thickness(10, 4),
                Margin = new Thickness(4, 2),
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(toggle, Dock.Right);
            toggle.IsCheckedChanged += (_, _) => minimapHost.IsVisible = toggle.IsChecked == true;
            topBar.Children.Insert(0, toggle);
        }
    }

    private static void MakeLeftToolRailScrollable(MainWindow window)
    {
        var quickActions = window.FindControl<WrapPanel>("QuickActions");
        if (quickActions?.Parent is not WrapPanel toolPanel || toolPanel.Parent is not Grid hostGrid)
            return;

        int index = hostGrid.Children.IndexOf(toolPanel);
        if (index < 0) return;

        int col = Grid.GetColumn(toolPanel);
        int row = Grid.GetRow(toolPanel);
        hostGrid.Children.RemoveAt(index);

        var children = new List<Control>(toolPanel.Children.Count);
        foreach (var child in toolPanel.Children)
            children.Add(child);
        toolPanel.Children.Clear();

        var twoCol = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            Spacing = 1,
            Margin = new Thickness(1)
        };
        foreach (var child in children)
        {
            if (child is WrapPanel wp) wp.Orientation = Avalonia.Layout.Orientation.Vertical;
            twoCol.Children.Add(child);
        }

        var scroller = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            Content = twoCol
        };
        Grid.SetColumn(scroller, col);
        Grid.SetRow(scroller, row);
        hostGrid.Children.Insert(index, scroller);
    }

    private bool IsShizukuDetected()
    {
        if (ShizukuStorageService.IsBinderAlive) return true;
        try
        {
            #pragma warning disable CA1422
            return context.PackageManager?.GetPackageInfo("moe.shizuku.privileged.api", 0) != null;
            #pragma warning restore CA1422
        }
        catch (PackageManager.NameNotFoundException)
        {
            return false;
        }
        catch
        {
            return false;
        }
    }

    public override async Task<(bool Handled, string? Path)> TryPickOpenWorldAsync(MainWindow owner)
    {
        if (IsShizukuDetected())
        {
            var (ready, err) = await ShizukuStorageService.EnsurePermissionAsync();
            if (ready)
            {
                var prefs = (owner.DataContext as MainWindowViewModel)?.Preferences ?? new EditorPreferences();
                var openPath = (owner.DataContext as MainWindowViewModel)?.SelectedDocument?.FilePath;
                var protectedMirrorPaths = new HashSet<string>(StringComparer.Ordinal);
                if (!string.IsNullOrEmpty(openPath))
                {
                    protectedMirrorPaths.Add(openPath);
                    protectedMirrorPaths.Add(DocumentService.SidecarPath(openPath));
                }

                var chosen = await WorldExplorerDialog.ShowAsync(
                    owner,
                    prefs,
                    ShizukuMirrorDir,
                    async ct =>
                    {
                        try
                        {
                            var (map, summary) = await ShizukuStorageService.SyncWorldsToMirrorAsync(
                                ShizukuMirrorDir, ShizukuManifestPath, ct, protectedMirrorPaths);
                            _shizukuDisplayFolder = summary;
                            lock (_pathsGate)
                            {
                                string? openRemote = null;
                                if (!string.IsNullOrEmpty(openPath))
                                    _shizukuPaths.TryGetValue(openPath, out openRemote);
                                _shizukuPaths.Clear();
                                foreach (var kv in map)
                                    _shizukuPaths[kv.Key] = kv.Value;
                                if (!string.IsNullOrEmpty(openPath) && openRemote != null)
                                    _shizukuPaths[openPath] = openRemote;
                            }
                        }
                        catch (OperationCanceledException) when (ct.IsCancellationRequested)
                        {
                            throw;
                        }
                        catch (IOException)
                        {
                            throw;
                        }
                        catch (Exception ex)
                        {
                            global::Android.Util.Log.Warn("TEditShizuku", $"Sync failed: {ex.Message}");
                            throw new IOException(Language.android_shizuku_not_running, ex);
                        }
                    },
                    localPath =>
                    {
                        string? remote;
                        lock (_pathsGate) _shizukuPaths.TryGetValue(localPath, out remote);
                        return remote != null ? (remote, ShizukuStorageService.FormatDisplaySource(remote)) : null;
                    },
                    () => _shizukuDisplayFolder);

                if (!string.IsNullOrEmpty(chosen))
                {
                    string? chosenRemote;
                    lock (_pathsGate) _shizukuPaths.TryGetValue(chosen, out chosenRemote);
                    if (chosenRemote != null)
                    {
                        var wEntry = ShizukuStorageService.FindManifestEntry(ShizukuManifestPath, chosenRemote);
                        var sEntry = ShizukuStorageService.FindManifestEntry(ShizukuManifestPath, DocumentService.SidecarPath(chosenRemote));
                        if (wEntry != null)
                        {
                            lock (_pathsGate)
                            {
                                _openedBaselines[chosen] = new OpenedRemoteBaseline(
                                    chosenRemote,
                                    (wEntry.SizeBytes, wEntry.ModifiedEpochSeconds),
                                    sEntry != null ? (sEntry.SizeBytes, sEntry.ModifiedEpochSeconds) : null);
                            }
                        }
                    }
                }
                return (true, chosen);
            }

            int fallbackChoice = await DialogService.ShowAsync(
                owner,
                "Shizuku",
                string.Format(Language.android_shizuku_fallback_prompt, err),
                Language.android_system_file_picker,
                Language.common_cancel);
            if (fallbackChoice != 0) return (true, null);
        }

        var (handled, safPath) = await TryBrowseWorldFileAsync(owner);
        return (handled, safPath);
    }

    public override async Task<(bool Handled, string? LocalPath)> TryBrowseWorldFileAsync(Control owner)
    {
        var storage = TopLevel.GetTopLevel(owner)?.StorageProvider;
        if (storage == null) return (true, null);

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Language.dialog_open_world_file,
            AllowMultiple = false,
            FileTypeFilter = [WorldFileType, FilePickerFileTypes.All]
        });
        if (files.Count == 0) return (true, null);

        var file = files[0];
        var safeName = SanitizeName(file.Name);
        if (!safeName.EndsWith(".wld", StringComparison.OrdinalIgnoreCase))
            safeName += ".wld";

        var localPath = Path.Combine(WorldsWorkingDir, $"{Guid.NewGuid():N}_{safeName}");
        await using (var src = await file.OpenReadAsync())
        await using (var dst = File.Create(localPath))
        {
            await src.CopyToAsync(dst);
        }

        lock (_pathsGate) _safFiles[localPath] = file;
        return (true, localPath);
    }

    public override async Task<(bool Handled, bool Saved)> TrySaveWorldAsync(
        MainWindow owner, DocumentViewModel doc, bool saveAs, SaveTarget? target)
    {
        if (owner.DataContext is not MainWindowViewModel vm || !vm.CanEdit)
            return (true, false);

        vm.ToolSelection.FinishGesture();

        bool forceSaveAs = saveAs || doc.OriginalBackupPath != null ||
            !string.Equals(Path.GetExtension(doc.FilePath), ".wld", StringComparison.OrdinalIgnoreCase);

        string? shizukuRemote = null;
        OpenedRemoteBaseline? openedBaseline = null;
        if (!forceSaveAs && doc.FilePath != null)
        {
            lock (_pathsGate)
            {
                _shizukuPaths.TryGetValue(doc.FilePath, out shizukuRemote);
                _openedBaselines.TryGetValue(doc.FilePath, out openedBaseline);
            }
        }

        if (shizukuRemote != null)
        {
            // Detect external changes on Android/data (.wld and paired .twld) using the immutable opened baseline.
            string remoteSidecar = DocumentService.SidecarPath(shizukuRemote);
            var baselineWorld = openedBaseline?.WorldStat
                ?? (ShizukuStorageService.FindManifestEntry(ShizukuManifestPath, shizukuRemote) is { } wM
                    ? (wM.SizeBytes, wM.ModifiedEpochSeconds) : ((long, long)?)null);
            var remoteStat = await ShizukuStorageService.TryGetRemoteStatAsync(shizukuRemote);
            bool modified = baselineWorld is { } bw && remoteStat is { } stat &&
                (stat.SizeBytes != bw.SizeBytes || stat.ModifiedEpochSeconds != bw.ModifiedEpochSeconds);

            if (!modified && doc.World.IsTModLoader)
            {
                var baselineSidecar = openedBaseline?.SidecarStat
                    ?? (ShizukuStorageService.FindManifestEntry(ShizukuManifestPath, remoteSidecar) is { } sM
                        ? (sM.SizeBytes, sM.ModifiedEpochSeconds) : ((long, long)?)null);
                var sidecarStat = await ShizukuStorageService.TryGetRemoteStatAsync(remoteSidecar);
                if (baselineSidecar is { } bs && sidecarStat is { } sStat &&
                    (sStat.SizeBytes != bs.SizeBytes || sStat.ModifiedEpochSeconds != bs.ModifiedEpochSeconds))
                    modified = true;
            }

            if (modified && !await DialogService.ConfirmAsync(owner, Language.dialog_world_modified_title,
                    string.Format(Language.dialog_world_modified_prompt, shizukuRemote)))
                return (true, false);

            using var operation = doc.TryBeginOperation(Language.progress_saving_world);
            if (operation == null) return (true, false);

            var shizukuTmp = Path.Combine(WorldsWorkingDir, $"shizuku_{Guid.NewGuid():N}.wld");
            var shizukuTmpSidecar = DocumentService.SidecarPath(shizukuTmp);
            string commitId = Guid.NewGuid().ToString("N")[..12];
            string stagedRemoteWorld = $"{shizukuRemote}.{commitId}.tedit-part";
            string stagedRemoteSidecar = $"{remoteSidecar}.{commitId}.tedit-part";
            bool pushedAnyRemote = false;
            var world = doc.World;
            var savedStamp = world.LastSave;
            var savedRevision = world.FileRevision;
            var savedVersion = world.Version;
            bool success = false;
            try
            {
                await vm.RunAsync(async progress =>
                {
                    await WriteWorldStagedAsync(world, shizukuTmp, target, progress);

                    bool hasSidecar = File.Exists(shizukuTmpSidecar);
                    int maxBackups = Math.Max(1, vm.Preferences.MaxBackups);

                    // Stage both .wld and .twld first, then atomically commit the pair in one shell invocation.
                    pushedAnyRemote = true;
                    await ShizukuStorageService.PushFileToStagingAsync(shizukuTmp, stagedRemoteWorld);
                    if (hasSidecar)
                        await ShizukuStorageService.PushFileToStagingAsync(shizukuTmpSidecar, stagedRemoteSidecar);

                    await ShizukuStorageService.CommitStagedPairAsync(
                        shizukuRemote,
                        stagedRemoteWorld,
                        hasSidecar ? remoteSidecar : null,
                        hasSidecar ? stagedRemoteSidecar : null,
                        maxBackups);

                    // Remote commit succeeded: now sync local mirror and update manifest + immutable baseline.
                    try { File.Copy(shizukuTmp, doc.FilePath!, overwrite: true); } catch { }
                    var freshStat = await ShizukuStorageService.TryGetRemoteStatAsync(shizukuRemote);
                    if (freshStat is { } updated && updated.ModifiedEpochSeconds > 0)
                    {
                        try
                        {
                            File.SetLastWriteTimeUtc(doc.FilePath!,
                                DateTimeOffset.FromUnixTimeSeconds(updated.ModifiedEpochSeconds).UtcDateTime);
                        }
                        catch { }
                    }
                    ShizukuStorageService.UpdateManifestEntry(ShizukuManifestPath, doc.FilePath!, shizukuRemote, freshStat);

                    (long SizeBytes, long ModifiedEpochSeconds)? freshSidecarStat = null;
                    if (hasSidecar)
                    {
                        string localSidecar = DocumentService.SidecarPath(doc.FilePath!);
                        try { File.Copy(shizukuTmpSidecar, localSidecar, overwrite: true); } catch { }
                        freshSidecarStat = await ShizukuStorageService.TryGetRemoteStatAsync(remoteSidecar);
                        if (freshSidecarStat is { } sUpdated && sUpdated.ModifiedEpochSeconds > 0)
                        {
                            try
                            {
                                File.SetLastWriteTimeUtc(localSidecar,
                                    DateTimeOffset.FromUnixTimeSeconds(sUpdated.ModifiedEpochSeconds).UtcDateTime);
                            }
                            catch { }
                        }
                        ShizukuStorageService.UpdateManifestEntry(ShizukuManifestPath, localSidecar, remoteSidecar, freshSidecarStat);
                    }

                    lock (_pathsGate)
                    {
                        _openedBaselines[doc.FilePath!] = new OpenedRemoteBaseline(shizukuRemote, freshStat, freshSidecarStat);
                    }
                });

                success = true;
                doc.MarkSaved(doc.FilePath!);
                _recovery?.ClearSession();
                return (true, true);
            }
            catch (Exception ex)
            {
                await DialogService.MessageAsync(owner, Language.common_error,
                    string.Format(Language.dialog_world_save_failed, ex.Message));
                return (true, false);
            }
            finally
            {
                if (!success)
                {
                    world.LastSave = savedStamp;
                    world.Version = savedVersion;
                    if (world.FileRevision != savedRevision) world.FileRevision = savedRevision;
                    if (pushedAnyRemote)
                        _ = ShizukuStorageService.TryDeleteRemoteFilesAsync(stagedRemoteWorld, stagedRemoteSidecar);
                }
                TryDeleteFile(shizukuTmp);
                TryDeleteFile(shizukuTmpSidecar);
            }
        }

        if (doc.World.IsTModLoader)
        {
            await DialogService.MessageAsync(owner, Language.common_error, Language.android_saf_tmodloader_unsupported);
            return (true, false);
        }

        IStorageFile? dest = null;
        if (!forceSaveAs && doc.FilePath != null)
        {
            lock (_pathsGate) _safFiles.TryGetValue(doc.FilePath, out dest);
        }

        bool isExistingKnownSaf = dest != null;
        if (dest == null)
        {
            var suggested = SanitizeName(string.IsNullOrWhiteSpace(doc.World.Title) ? "world" : doc.World.Title);
            dest = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = Language.dialog_save_world_as,
                SuggestedFileName = suggested,
                DefaultExtension = "wld",
                FileTypeChoices = [WorldFileType]
            });
            if (dest == null) return (true, false);
        }

        using var safOperation = doc.TryBeginOperation(Language.progress_saving_world);
        if (safOperation == null) return (true, false);

        var tempPath = Path.Combine(WorldsWorkingDir, $"save_{Guid.NewGuid():N}.wld");
        var tempSidecar = DocumentService.SidecarPath(tempPath);
        var safWorld = doc.World;
        var safSavedStamp = safWorld.LastSave;
        var safSavedRevision = safWorld.FileRevision;
        var safSavedVersion = safWorld.Version;
        bool safSuccess = false;
        try
        {
            string localCopy = string.Empty;
            await vm.RunAsync(async progress =>
            {
                await WriteWorldStagedAsync(safWorld, tempPath, target, progress);

                var stagedInfo = new FileInfo(tempPath);
                if (!stagedInfo.Exists || stagedInfo.Length <= 0)
                    throw new IOException("Staged world file is empty.");

                // Snapshot previous content before overwriting via SAF (both direct Save and Save As over an existing file).
                string backupKey = ComputeSafBackupKey(dest);
                int maxBackups = Math.Max(1, vm.Preferences.MaxBackups);
                if (isExistingKnownSaf && !string.IsNullOrEmpty(doc.FilePath) && File.Exists(doc.FilePath))
                {
                    string sourceCopy = doc.FilePath;
                    await Task.Run(() => BackupSafWorkingCopy(sourceCopy, backupKey, maxBackups));
                }
                else
                {
                    await BackupExistingStorageFileAsync(dest, backupKey, maxBackups);
                }

                // Always require seekable stream for .wld writes so Save As overwriting an existing file cannot leave trailing bytes.
                await WriteFileToStorageAsync(tempPath, stagedInfo.Length, dest, requireSeekable: true);

                var previousPath = doc.FilePath;
                bool reusePath;
                lock (_pathsGate)
                    reusePath = !forceSaveAs && doc.FilePath != null && _safFiles.ContainsKey(doc.FilePath);

                localCopy = reusePath
                    ? doc.FilePath!
                    : Path.Combine(WorldsWorkingDir, $"{Guid.NewGuid():N}_{SanitizeName(dest.Name)}");
                try { File.Copy(tempPath, localCopy, overwrite: true); } catch { }

                lock (_pathsGate)
                {
                    _safFiles[localCopy] = dest;
                    if (!string.IsNullOrEmpty(previousPath) &&
                        !string.Equals(previousPath, localCopy, StringComparison.Ordinal) &&
                        _safFiles.Remove(previousPath))
                    {
                        DeleteSafWorkingCopy(previousPath);
                    }
                }
            });

            safSuccess = true;
            doc.MarkSaved(localCopy);
            _recovery?.ClearSession();
            return (true, true);
        }
        catch (Exception ex)
        {
            await DialogService.MessageAsync(owner, Language.common_error,
                string.Format(Language.dialog_world_save_failed, ex.Message));
            return (true, false);
        }
        finally
        {
            if (!safSuccess)
            {
                safWorld.LastSave = safSavedStamp;
                safWorld.Version = safSavedVersion;
                if (safWorld.FileRevision != safSavedRevision) safWorld.FileRevision = safSavedRevision;
            }
            TryDeleteFile(tempPath);
            TryDeleteFile(tempSidecar);
        }
    }

    private static async Task WriteWorldStagedAsync(
        World world, string stagedPath, SaveTarget? target, IProgress<ProgressChangedEventArgs> progress)
    {
        if (target?.WinPhone == true)
        {
            await World.SaveWinPhoneAsync(world, stagedPath, progress, bytes => File.WriteAllBytes(stagedPath, bytes));
            return;
        }

        int outputVersion = target?.Version ?? 0;
        if (outputVersion == 0 && !world.IsWinPhone && (world.IsV0 || world.Version == 38))
            outputVersion = (int)world.Version;

        await World.SaveAsync(world, stagedPath,
            versionOverride: outputVersion,
            incrementRevision: true,
            preserveAll: target?.PreserveAll ?? true,
            progress: progress);
    }

    private static async Task WriteFileToStorageAsync(string localPath, long expectedBytes, IStorageFile dest, bool requireSeekable)
    {
        await using var src = File.OpenRead(localPath);
        await using var dst = await dest.OpenWriteAsync();
        if (dst.CanSeek)
        {
            dst.Position = 0;
            dst.SetLength(0);
        }
        else if (requireSeekable)
        {
            throw new IOException(Language.android_saf_nonseekable_stream);
        }

        long written = 0;
        var buffer = new byte[65536];
        int read;
        while ((read = await src.ReadAsync(buffer)) > 0)
        {
            await dst.WriteAsync(buffer.AsMemory(0, read));
            written += read;
        }
        await dst.FlushAsync();
        if (written != expectedBytes)
            throw new IOException($"Incomplete write ({written}/{expectedBytes} bytes).");
    }

    private static string ComputeSafBackupKey(IStorageFile dest)
    {
        string raw = dest.Path?.ToString() ?? dest.Name;
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        string shortHash = Convert.ToHexString(hash)[..8];
        return $"{SanitizeName(dest.Name)}.{shortHash}";
    }

    private void BackupSafWorkingCopy(string existingLocalPath, string backupKey, int maxBackups)
    {
        string stamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss");
        string dst = Path.Combine(SafBackupsDir, $"{backupKey}.{stamp}.bak");
        File.Copy(existingLocalPath, dst, overwrite: true);

        // Prune oldest backups beyond maxBackups for this world.
        PruneSafBackups(backupKey, maxBackups);
    }

    private async Task BackupExistingStorageFileAsync(IStorageFile dest, string backupKey, int maxBackups)
    {
        try
        {
            await using var existing = await dest.OpenReadAsync();
            var probe = new byte[1];
            int firstRead = await existing.ReadAsync(probe);
            if (firstRead == 0) return;

            string stamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss");
            string dst = Path.Combine(SafBackupsDir, $"{backupKey}.{stamp}.bak");
            await using (var outStream = File.Create(dst))
            {
                await outStream.WriteAsync(probe);
                await existing.CopyToAsync(outStream);
            }
            PruneSafBackups(backupKey, maxBackups);
        }
        catch (Exception ex)
        {
            // If the destination already has non-zero content, abort rather than silently truncating without backup.
            ulong existingSize = 0;
            try
            {
                var props = await dest.GetBasicPropertiesAsync();
                existingSize = props.Size ?? 0;
            }
            catch { }

            if (existingSize > 0)
                throw new IOException($"Failed to back up existing destination ({existingSize} bytes): {ex.Message}", ex);

            global::Android.Util.Log.Warn("TEditSaf", $"Skipping pre-save probe backup for new Save As target: {ex.Message}");
        }
    }

    private void PruneSafBackups(string backupKey, int maxBackups)
    {
        var copies = Directory.EnumerateFiles(SafBackupsDir, $"{backupKey}.*.bak")
            .Select(p => new FileInfo(p))
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .Skip(Math.Clamp(maxBackups, 1, 10));
        foreach (var old in copies)
        {
            try { old.Delete(); } catch { }
        }
    }

    private void SyncOpenedBaselineForCurrentDocument(DocumentViewModel? currentDoc)
    {
        string? activePath = currentDoc?.FilePath;
        string? remoteToFetch = null;

        lock (_pathsGate)
        {
            _activeBaselinePath = activePath;
            if (_openedBaselines.Count > 0)
            {
                var staleKeys = new List<string>();
                foreach (var k in _openedBaselines.Keys)
                {
                    if (!string.Equals(k, activePath, StringComparison.Ordinal))
                        staleKeys.Add(k);
                }
                foreach (var k in staleKeys)
                    _openedBaselines.Remove(k);
            }

            if (!string.IsNullOrEmpty(activePath) &&
                (!_openedBaselines.TryGetValue(activePath, out var existing) || existing.WorldStat == null) &&
                _shizukuPaths.TryGetValue(activePath, out var remote))
            {
                remoteToFetch = remote;
            }
        }

        if (activePath != null && remoteToFetch != null)
        {
            _ = Task.Run(async () =>
            {
                var wStat = await ShizukuStorageService.TryGetRemoteStatAsync(remoteToFetch).ConfigureAwait(false);
                var sStat = await ShizukuStorageService.TryGetRemoteStatAsync(DocumentService.SidecarPath(remoteToFetch)).ConfigureAwait(false);
                lock (_pathsGate)
                {
                    if (string.Equals(_activeBaselinePath, activePath, StringComparison.Ordinal) &&
                        (!_openedBaselines.TryGetValue(activePath, out var existing) || existing.WorldStat == null))
                    {
                        _openedBaselines[activePath] = new OpenedRemoteBaseline(remoteToFetch, wStat, sStat);
                    }
                }
            });
        }
    }

    private static void TryDeleteFile(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    public override async Task<(bool Handled, bool Saved, string? FileName)> TrySaveGeneratedFileAsync(
        Control owner,
        string title,
        string defaultExtension,
        string suggestedFileName,
        IReadOnlyList<FilePickerFileType> choices,
        Func<string, Task> writeLocalFileAsync)
    {
        var topLevel = TopLevel.GetTopLevel(owner);
        if (topLevel?.StorageProvider is not { } storage)
            return (true, false, null);

        var dest = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            DefaultExtension = defaultExtension,
            SuggestedFileName = suggestedFileName,
            FileTypeChoices = choices
        });
        if (dest == null) return (true, false, null);

        string ext = Path.GetExtension(dest.Name)?.TrimStart('.') ?? string.Empty;
        if (string.IsNullOrWhiteSpace(ext)) ext = defaultExtension;
        var tempPath = Path.Combine(TempExportDir, $"{Guid.NewGuid():N}.{SanitizeName(ext)}");
        try
        {
            await writeLocalFileAsync(tempPath);
            var info = new FileInfo(tempPath);
            if (!info.Exists || info.Length <= 0)
                return (true, false, null);

            await WriteFileToStorageAsync(tempPath, info.Length, dest, requireSeekable: false);
            return (true, true, dest.Name);
        }
        finally
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
        }
    }

    public override async Task<bool> TryRenderPlayerMapAsync(MainWindow owner, DocumentViewModel doc)
    {
        var (ready, err) = await ShizukuStorageService.EnsurePermissionAsync();
        if (!ready)
        {
            var msg = string.IsNullOrEmpty(err)
                ? Language.android_playermap_shizuku_required
                : $"{err}\n\n{Language.android_playermap_shizuku_required}";
            await DialogService.MessageAsync(owner, Language.plugin_playermap_title, msg);
            return true;
        }

        List<ShizukuWorldFile> players;
        try
        {
            players = await ShizukuStorageService.ScanTerrariaPlayersAsync();
        }
        catch (Exception ex)
        {
            await DialogService.MessageAsync(owner, Language.plugin_playermap_title, ex.Message);
            return true;
        }

        if (players.Count == 0)
        {
            await DialogService.MessageAsync(owner, Language.plugin_playermap_title, Language.android_playermap_no_players);
            return true;
        }

        var selected = await PickRemotePlayerAsync(owner, players);
        if (selected == null) return true;

        string playerName = Path.GetFileNameWithoutExtension(selected.Name);
        if (string.IsNullOrWhiteSpace(playerName) || playerName is "." or "..")
            return true;
        string safeLocalPlayerName = SanitizeName(playerName);
        string remoteDir = (Path.GetDirectoryName(selected.RemotePath) ?? string.Empty).Replace('\\', '/').TrimEnd('/');
        string remotePlayerFolder = $"{remoteDir}/{playerName}";
        string mapFileName = PlayerMapFile.FileName(doc.World);
        string remoteMapPath = $"{remotePlayerFolder}/{mapFileName}";

        var existingStat = await ShizukuStorageService.TryGetRemoteStatAsync(remoteMapPath);
        if (existingStat != null &&
            !await DialogService.ConfirmAsync(owner, Language.plugin_pixelart_overwrite_existing, remoteMapPath))
            return true;

        string tempRoot = Path.Combine(TempExportDir, $"pmap_{Guid.NewGuid():N}");
        string tempPlayerFolder = Path.Combine(tempRoot, safeLocalPlayerName);
        string stagedRemoteMap = $"{remoteMapPath}.{Guid.NewGuid():N}.tedit-part";
        bool pushedRemote = false;

        try
        {
            Directory.CreateDirectory(tempPlayerFolder);
            bool completed = await owner.RunPluginWorkAsync(Language.plugin_playermap_title, async token =>
            {
                await PlayerMapFile.BuildMapAsync(doc.World, tempPlayerFolder, token);
                string localMapPath = Path.Combine(tempPlayerFolder, mapFileName);
                if (!File.Exists(localMapPath))
                    throw new FileNotFoundException(mapFileName);

                token.ThrowIfCancellationRequested();
                await ShizukuStorageService.EnsureRemoteDirectoryAsync(remotePlayerFolder);
                token.ThrowIfCancellationRequested();
                pushedRemote = true;
                await ShizukuStorageService.PushFileToStagingAsync(localMapPath, stagedRemoteMap);
                token.ThrowIfCancellationRequested();
                await ShizukuStorageService.CommitStagedPairAsync(remoteMapPath, stagedRemoteMap, null, null, maxBackups: 3);
            });

            if (completed)
                await DialogService.MessageAsync(owner, Language.plugin_playermap_title, Language.plugin_playermap_completed);
        }
        catch (Exception ex)
        {
            await DialogService.MessageAsync(owner, Language.plugin_playermap_title, ex.Message);
        }
        finally
        {
            if (pushedRemote)
                _ = ShizukuStorageService.TryDeleteRemoteFilesAsync(stagedRemoteMap);
            try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true); } catch { }
        }

        return true;
    }

    private sealed record PlayerChoice(ShizukuWorldFile File, string Title, string Subtitle);

    private static async Task<ShizukuWorldFile?> PickRemotePlayerAsync(MainWindow owner, List<ShizukuWorldFile> players)
    {
        var items = players.Select(p => new PlayerChoice(
            p,
            Path.GetFileNameWithoutExtension(p.Name),
            ShizukuStorageService.FormatDisplaySource(p.RemotePath))).ToList();

        var listBox = new ListBox
        {
            ItemsSource = items,
            SelectedIndex = 0,
            MaxHeight = 320,
            MinWidth = 280,
            ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<PlayerChoice>((entry, _) =>
            {
                if (entry == null) return new Panel();
                return new StackPanel
                {
                    Margin = new Thickness(4, 2),
                    Spacing = 2,
                    Children =
                    {
                        new TextBlock { Text = entry.Title, FontWeight = Avalonia.Media.FontWeight.SemiBold },
                        new TextBlock { Text = entry.Subtitle, FontSize = 11, Opacity = 0.75, TextWrapping = Avalonia.Media.TextWrapping.Wrap }
                    }
                };
            })
        };

        var okBtn = new Avalonia.Controls.Button { Content = Language.common_ok, MinWidth = 76, Classes = { "accent" } };
        var cancelBtn = new Avalonia.Controls.Button { Content = Language.common_cancel, MinWidth = 76 };

        var dialog = new AndroidWindow
        {
            Title = Language.dialog_select_player_file,
            SizeToContent = SizeToContent.WidthAndHeight,
            MaxWidth = 520,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(14),
                Spacing = 10,
                Children =
                {
                    new TextBlock { Text = Language.android_playermap_select_prompt, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                    listBox,
                    new StackPanel
                    {
                        Orientation = Avalonia.Layout.Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Spacing = 8,
                        Children = { cancelBtn, okBtn }
                    }
                }
            }
        };

        okBtn.Click += (_, _) => dialog.Close(listBox.SelectedIndex >= 0 ? items[listBox.SelectedIndex].File : null);
        cancelBtn.Click += (_, _) => dialog.Close(null);
        listBox.DoubleTapped += (_, _) =>
        {
            if (listBox.SelectedIndex >= 0)
                dialog.Close(items[listBox.SelectedIndex].File);
        };

        return await dialog.ShowDialog<ShizukuWorldFile?>(owner);
    }

    public override Task<bool> TryLaunchUrlAsync(string url)
    {
        try
        {
            var intent = new Intent(Intent.ActionView, AndroidUri.Parse(url));
            intent.AddFlags(ActivityFlags.NewTask);
            context.StartActivity(intent);
            return Task.FromResult(true);
        }
        catch
        {
            return Task.FromResult(false);
        }
    }

    private void DeleteSafWorkingCopy(string localPath)
    {
        try
        {
            string workingDir = Path.GetFullPath(WorldsWorkingDir);
            string fullPath = Path.GetFullPath(localPath);
            if (!fullPath.StartsWith(workingDir + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                return;
            if (File.Exists(fullPath)) File.Delete(fullPath);
        }
        catch { }
    }

    private static string SanitizeName(string name) =>
        string.Join("_", name.Split(Path.GetInvalidFileNameChars()));
}
