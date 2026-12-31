using TEdit.Editor.Session;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using TEdit.Editor.Undo;
using TEdit.Geometry;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit.UI;
using TEdit.UI.Xaml;
using TEdit.ViewModel;
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Tools;

namespace TEdit5.Views;

public partial class MainWindow : Window
{
    private MainWindowViewModel Model => (MainWindowViewModel)DataContext!;
    private ColumnDefinition PanelColumn => Workspace.ColumnDefinitions[2];
    private DocumentViewModel? _current;
    private readonly MouseTile _hover = new();
    private readonly List<(Control Control, Func<bool> Enabled)> _actions = [];
    private readonly List<Action> _shortcutBindings = [];
    private bool _closing, _confirmed;
    private static FilePickerFileType WorldType => new(Language.dialog_open_world_file) { Patterns = ["*.wld"] };

    public MainWindow()
    {
        InitializeComponent();
        BuildMenus();
        InitializeInput();
        SizeChanged += (_, args) =>
        {
            var compact = args.NewSize.Width < 1280;
            StatusGroups.Orientation = compact ? Avalonia.Layout.Orientation.Vertical : Avalonia.Layout.Orientation.Horizontal;
            StatusLine.Height = compact ? 52 : 24;
            MinimapHost.Width = args.NewSize.Width < 1050 ? 182 : 302;
        };
        DataContextChanged += (_, _) =>
        {
            if (DataContext is not MainWindowViewModel model) return;
            model.ConfirmLoad = (title, message) => DialogService.ConfirmLoadAsync(this, title, message);
            model.ConfirmScript = (title, message) => DialogService.ConfirmAsync(this, title, message);
            model.HasUnsavedPanelChanges = () => SidebarView.HasUnsavedChanges || HasRecording;
            model.ConfirmRecordingAsync = ConfirmRecordingAsync;
            model.Preferences.ShortcutsChanged += RefreshShortcuts;
            model.ToolSelection.PropertyChanged += SelectionCursorChanged;
            model.ToolSelection.Settings.Selection.PropertyChanged += SelectionCursorChanged;
            RefreshShortcuts();
            model.PropertyChanged += ModelChanged;
            model.Sidebar.Changed += ResizePanel;
            ResizePanel();
            BindDocument();
        };
        AddHandler(DragDrop.DropEvent, DropWorld);
        Splitter.DragCompleted += (_, _) =>
        {
            if (!Model.Sidebar.IsCollapsed)
                Model.Preferences.PanelWidth = Math.Clamp(PanelColumn.ActualWidth, 200, 600);
        };
        Closing += ConfirmClosing;
        Closed += (_, _) =>
        {
            if (DataContext is not MainWindowViewModel model) return;
            model.ToolSelection.CapturePreferences(model.Preferences);
            model.Preferences.Save();
            model.Preferences.ShortcutsChanged -= RefreshShortcuts;
            model.ToolSelection.PropertyChanged -= SelectionCursorChanged;
            model.ToolSelection.Settings.Selection.PropertyChanged -= SelectionCursorChanged;
            model.PropertyChanged -= ModelChanged;
            model.Sidebar.Changed -= ResizePanel;
            model.Dispose();
        };
    }

    private void ResizePanel()
    {
        bool collapsed = Model.Sidebar.IsCollapsed;
        // Allow narrow search panes while keeping paired controls on the same screen.
        PanelColumn.MinWidth = collapsed ? 50 : Model.Sidebar.Selected is
            SidebarTab.Find or SidebarTab.Filter or SidebarTab.NbtExplorer or SidebarTab.History ? 300 : 408;
        PanelColumn.Width = new GridLength(collapsed ? 50 : Math.Max(PanelColumn.MinWidth, Model.Preferences.PanelWidth));
        Splitter.IsEnabled = !collapsed && Model.IsIdle;
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(Model.SelectedDocument)) BindDocument();
        if (args.PropertyName == nameof(Model.IsIdle)) RefreshActions();
        if (args.PropertyName == nameof(Model.CanEdit)) RefreshSelectionCursor();
    }

    private void BindDocument()
    {
        if (_current != null)
        {
            _current.PropertyChanged -= DocumentChanged;
            _current.Selection.PropertyChanged -= SelectionChanged;
            _current.UndoManager.PropertyChanged -= SelectionChanged;
        }
        _current = Model.SelectedDocument;
        if (_current != null)
        {
            _current.PropertyChanged += DocumentChanged;
            _current.Selection.PropertyChanged += SelectionChanged;
            _current.UndoManager.PropertyChanged += SelectionChanged;
        }
        RefreshActions();
        UpdateHover();
    }

    private void SelectionChanged(object? sender, PropertyChangedEventArgs args) => RefreshActions();
    private void DocumentChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(DocumentViewModel.CursorTileCoordinate)) UpdateHover();
        if (args.PropertyName == nameof(DocumentViewModel.Paste)) RefreshSelectionCursor();
        if (args.PropertyName is nameof(DocumentViewModel.SelectedSchematic) or nameof(DocumentViewModel.Paste)
            or nameof(DocumentViewModel.ExportSelection) or nameof(DocumentViewModel.ExportMapTilesAction))
            RefreshActions();
    }

    private void RefreshActions()
    {
        SidebarView.SetIdle(Model.IsIdle);
        Splitter.IsEnabled = Model.IsIdle && !Model.Sidebar.IsCollapsed;
        foreach (var (control, enabled) in _actions) control.IsEnabled = Model.IsIdle && enabled();
    }

    private void UpdateHover()
    {
        if (_current is not { } doc) return;
        var world = doc.World;
        int x = (int)doc.CursorTileCoordinate.X, y = (int)doc.CursorTileCoordinate.Y;
        if (!world.ValidTileLocation(x, y)) return;
        _hover.Tile = world.Tiles[x, y];
        _hover.UpdateDepth(x, y, world.TilesWide, world.TilesHigh, world.GroundLevel, world.RockLevel);
        PositionText.Text = new Vector2Int32(x, y).ToString();
        DepthText.Text = _hover.DepthText;
        TileText.Text = _hover.TileName;
        WallText.Text = _hover.WallName;
        ExtrasText.Text = _hover.TileExtras;
        FrameText.Content = _hover.UV.ToString();
        PaintText.Text = _hover.Paint;
    }

    private async void EditFrames(object? sender, RoutedEventArgs e)
    {
        if (!Model.CanEdit || _current is not { Selection.IsActive: true, Paste: null } doc) return;
        using var operation = doc.TryBeginOperation(Language.history_edit_frames);
        if (operation == null) return;
        await RunAsync(() => new UVEditorWindow(doc, operation).ShowDialog(this));
        UpdateHover();
    }

    private void MinimapPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_current is not { CanFocus: true } doc || sender is not Control map) return;
        var point = e.GetPosition(map);
        doc.RequestFocus((int)(point.X / map.Bounds.Width * doc.World.TilesWide),
            (int)(point.Y / map.Bounds.Height * doc.World.TilesHigh));
    }

    private async Task RunAsync(Func<Task> action)
    {
        try { await action(); }
        catch (Exception ex)
        {
            DesktopDiagnostics.Record(ex);
            await DialogService.MessageAsync(this, Language.common_error, ex.Message);
        }
    }

    private void BuildMenus()
    {
        MenuItem Menu(string label)
        {
            var menu = new MenuItem { Header = label };
            MainMenu.Items.Insert(MainMenu.Items.IndexOf(ContentVersionMenu), menu);
            return menu;
        }
        Button Quick(string label, object content, Func<Task> action, Func<bool> enabled)
        {
            var button = new Button { Content = content, Width = 32, Height = 32, Margin = new Thickness(1),
                Padding = new Thickness(3), HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center };
            ToolTip.SetTip(button, label);
            AutomationProperties.SetName(button, label);
            button.Click += async (_, _) => await RunAsync(action);
            QuickActions.Children.Add(button);
            _actions.Add((button, enabled));
            return button;
        }
        static Func<Task> Sync(Action action) => () => { action(); return Task.CompletedTask; };
        void Add(MenuItem? menu, string label, Func<Task>? run = null, string? key = null, string? icon = null,
            Func<bool>? can = null, bool quick = false)
        {
            Func<bool> enabled = () => run != null && (can?.Invoke() ?? true);
            MenuItem? item = null;
            if (menu != null)
            {
                item = new MenuItem { Header = label, Icon = icon == null ? null : EditorIcons.Create(icon + "20", 14) };
                if (run != null) item.Click += async (_, _) => await RunAsync(run);
                menu.Items.Add(item);
                _actions.Add((item, enabled));
            }
            if (run != null && key != null)
            {
                _shortcutBindings.Add(() =>
                {
                    var gestures = ShortcutBindings.GetBindings(Model.Preferences, key);
                    if (item != null) item.InputGesture = gestures.Select(g => g.Keyboard).FirstOrDefault(g => g != null);
                    foreach (var gesture in gestures) _keys.Add((gesture, key, run, enabled));
                });
            }
            if (quick && icon != null) Quick(label, EditorIcons.Create(icon + "24", 20), run ?? (() => Task.CompletedTask), enabled);
        }
        bool HasWorld() => Model.CanEdit;
        bool Selected() => Model.CanEdit && _current is { Selection.IsActive: true, Paste: null };
        var file = Menu(Language.menu_file);
        Add(file, Language.menu_file_new, NewWorldAsync, "file.new", "DocumentAdd", quick: true);
        Add(file, Language.menu_file_open, OpenDialogAsync, "file.open", "FolderOpen", quick: true);
        file.Items.Add(new Separator());
        Add(file, Language.menu_file_save, () => SaveAsync(false), "file.save", "Save", HasWorld, true);
        Add(file, Language.menu_file_saveas, () => SaveAsync(true), "file.saveas", "SaveEdit", HasWorld);
        Add(file, Language.menu_file_saveasversion, async () =>
        {
            var target = await new SaveAsVersionDialog().ShowDialog<SaveTarget?>(this);
            if (target != null) await SaveAsync(true, target);
        }, "file.saveasversion", icon: "SaveMultiple", can: HasWorld);
        file.Items.Add(new Separator());
        var languages = new MenuItem { Header = Language.menu_language };
        file.Items.Add(languages);
        void RefreshLanguage()
        {
            if (DataContext is not MainWindowViewModel model) return;
            foreach (var choice in languages.Items.OfType<MenuItem>())
                choice.IsChecked = Equals(choice.Tag, model.Preferences.Language);
        }
        DataContextChanged += (_, _) => RefreshLanguage();
        foreach (var (code, label) in Languages())
        {
            var item = new MenuItem { Header = label, Tag = code, ToggleType = MenuItemToggleType.Radio };
            item.Click += async (_, _) =>
            {
                Model.Preferences.Language = code;
                Model.Preferences.Save();
                RefreshLanguage();
                await RunAsync(() => OfferLanguageRestartAsync(label));
            };
            languages.Items.Add(item);
        }
        Add(file, Language.menu_help_settings, async () =>
        {
            var previous = Model.Preferences.Language;
            var previousChannel = Model.Preferences.UpdateChannel;
            await Tools.SettingsDialog.ShowAsync(this, Model);
            if (previousChannel != Model.Preferences.UpdateChannel || Model.Preferences.UpdateMode == UpdateMode.Disabled)
                SetUpdateAvailable(false);
            ApplyBackdrop();
            if (previous == Model.Preferences.Language) return;
            RefreshLanguage();
            var label = Languages().FirstOrDefault(item => item.Item1 == Model.Preferences.Language).Item2
                ?? Language.enum_LanguageSelection_Automatic;
            await OfferLanguageRestartAsync(label);
        }, "app.settings", "Settings");
        Add(file, Language.menu_file_export_map_tiles, () => ExportAsync(0),
            can: () => _current is { ExportMapTilesAction: not null, Paste: null });
        Add(file, Language.menu_file_update, CheckForUpdatesAsync, icon: "ArrowSync");
        Add(file, Language.menu_file_exit, Sync(Close));

        foreach (var (label, direction) in new[] { (Language.menu_toolbar_zoom_in, 1), (Language.menu_toolbar_zoom_out, -1) })
        {
            Quick(label, EditorIcons.Create(direction > 0 ? "ZoomIn24" : "ZoomOut24", 20),
                Sync(() => _current?.RequestZoom(direction, keyboard: false)), HasWorld);
            Add(null, label, Sync(() => _current?.RequestZoom(direction, keyboard: true)),
                direction > 0 ? "nav.zoom.in" : "nav.zoom.out", can: HasWorld);
        }
        var edit = Menu(Language.menu_edit);
        Add(edit, Language.menu_edit_undo, Sync(() =>
        {
            if (Model.ToolSelection.Drawing.Active) Model.ToolSelection.Drawing.Cancel();
            else _current!.NavigateHistory(_current.UndoManager.CurrentIndex - 1);
        }), "edit.undo", "ArrowUndo", () => Model.ToolSelection.Drawing.Active || _current?.UndoManager.CurrentIndex > 0, true);
        Add(edit, Language.menu_edit_redo, Sync(() => _current!.NavigateHistory(_current.UndoManager.CurrentIndex + 1)),
            "edit.redo", "ArrowRedo", () => _current?.UndoManager.RedoCount > 0, true);
        edit.Items.Add(new Separator());
        Add(edit, Language.menu_edit_delete, Sync(() => _current!.DeleteSelection(Language.menu_edit_delete)),
            "selection.delete", "Delete", Selected, true);
        Add(null, Language.menu_edit_crop, () => ResizeAsync(true), "edit.crop", "Crop", Selected, quick: true);
        Add(null, Language.menu_edit_expand, () => ResizeAsync(false), "edit.expand", "ArrowExpand", () => Model.CanEdit && _current?.Paste == null, quick: true);
        Add(edit, Language.menu_edit_copy, Sync(() => CopySelection(cut: false)), "edit.copy", "Copy", Selected, true);
        Add(edit, Language.menu_edit_cut, Sync(() =>
        {
            CopySelection(cut: true);
            _current!.DeleteSelection(Language.history_cut);
        }), "edit.cut", "Cut", Selected);
        bool Pasting() => _current?.Paste != null;
        Add(edit, Language.menu_edit_paste, Sync(() => _current!.StartPaste()), "edit.paste", "ClipboardPaste",
            can: () => _current?.SelectedSchematic != null && !Pasting());
        Add(null, Language.paste_tooltip_accept, () => _current!.Paste!.AcceptAsync(), "paste.accept", can: Pasting);
        Add(null, Language.paste_tooltip_cancel, Sync(() => _current!.Paste!.Cancel()), "nav.reset", can: Pasting);
        Add(null, string.Empty, Sync(() => Model.ToolSelection.ClearWireTrace()), "nav.reset",
            can: () => Model.ToolSelection.WireTraceHighlight != null);
        Add(null, string.Empty, Sync(() => Model.ToolSelection.ResetRouting()), "nav.reset",
            can: () => HasWorld() && Model.ToolSelection.CanRoute && !Model.ToolSelection.IsWireModeOff);
        Add(null, string.Empty, Sync(() => Model.ToolSelection.CycleWireMode()), "editor.wire.modecycle",
            can: () => HasWorld() && Model.ToolSelection.CanRoute);
        Add(null, string.Empty, Sync(() => Model.ToolSelection.ToggleVerticalFirst()), "editor.wire.togglehv",
            can: () => HasWorld() && Model.ToolSelection.IsRouting);
        var picker = () => Model.ToolSelection.TilePicker;
        Add(null, string.Empty, Sync(() => picker().RedWireActive ^= true), "editor.wire.color1", can: HasWorld);
        Add(null, string.Empty, Sync(() => picker().BlueWireActive ^= true), "editor.wire.color2", can: HasWorld);
        Add(null, string.Empty, Sync(() => picker().GreenWireActive ^= true), "editor.wire.color3", can: HasWorld);
        Add(null, string.Empty, Sync(() => picker().YellowWireActive ^= true), "editor.wire.color4", can: HasWorld);
        Add(null, string.Empty, Sync(() => picker().IsEraser ^= true), "toggle.eraser", can: HasWorld);
        Add(null, string.Empty, Sync(() => picker().TileStyleActive ^= true), "toggle.tile", can: HasWorld);
        Add(null, string.Empty, Sync(() => picker().WallStyleActive ^= true), "toggle.wall", can: HasWorld);
        Add(null, string.Empty, Sync(() => picker().Swap()), "toggle.swap", can: HasWorld);
        Add(null, Language.paste_tooltip_flip_h, Sync(() => _current!.Paste!.FlipH()), "paste.flip.h", can: Pasting);
        Add(null, Language.paste_tooltip_flip_v, Sync(() => _current!.Paste!.FlipV()), "paste.flip.v", can: Pasting);
        Add(null, Language.paste_tooltip_rotate_cw, Sync(() => _current!.Paste!.RotateCW()), "paste.rotate.cw", can: Pasting);
        Add(null, Language.paste_tooltip_rotate_ccw, Sync(() => _current!.Paste!.RotateCCW()), "paste.rotate.ccw", can: Pasting);
        Add(edit, Language.input_selection_all, Sync(SelectAll), "selection.all", can: HasWorld);
        Add(edit, Language.toolbar_deselect, Sync(() => Model.ToolSelection.Deselect()), "selection.none", can: Selected);
        foreach (var tool in new[] { "Arrow", "Brush", "Shape", "Pencil", "Selection", "Point", "Picker", "Hammer", "Fill", "Morph", "Sprite2" })
            Add(null, string.Empty, Sync(() => Model.ToolSelection.SelectTool(tool)),
                tool == "Sprite2" ? "tool.sprite" : "tool." + tool.ToLowerInvariant(),
                can: () => HasWorld() && Model.ToolSelection.Tools.Any(t => t.Name == tool));
        foreach (var (name, x, y) in new[] { ("up", 0, -1), ("down", 0, 1), ("left", -1, 0), ("right", 1, 0) })
        foreach (bool fast in new[] { false, true })
            Add(null, string.Empty, Sync(() => _current?.PanRequested?.Invoke(x, y, fast)),
                "nav.scroll." + name + (fast ? ".fast" : ""), can: HasWorld);
        var export = new MenuItem { Header = Language.menu_edit_export_selection };
        edit.Items.Add(export);
        _actions.Add((export, Selected));
        foreach (var (label, scale) in new[] { (Language.menu_edit_export_pixel_map, 1),
                     (Language.menu_edit_export_quarter_texture, 4), (Language.menu_edit_export_half_texture, 8),
                     (Language.menu_edit_export_full_texture, 16), (Language.menu_edit_export_map_tiles, 0) })
            Add(export, label, () => ExportAsync(scale),
                can: () => Selected() && (scale == 0 ? _current?.ExportMapTilesAction != null : _current?.ExportSelection != null));
        var layers = Menu(Language.menu_layers);
        var plugins = Menu(Language.menu_plugins);
        BuildPlugins(plugins);
        BuildLayers(layers, Menu(Language.menu_debug));
        var help = Menu(Language.menu_help);
        Add(help, Language.menu_help_wiki, () => LaunchAsync("https://github.com/TEdit/Terraria-Map-Editor/wiki"), "help.wiki", icon: "QuestionCircle");
        Add(help, Language.menu_help_log, () => LaunchAsync(DesktopDiagnostics.CurrentLog), icon: "DocumentSearch");
        Add(help, Language.menu_help_save_diagnostics, () => DesktopDiagnostics.SaveAsync(this));
        Add(help, Language.menu_help_about, () => new AboutWindow().ShowDialog(this));
    }

    /// <summary>Browser layout is LTR-only and only ar-BH resources exist, so Arabic stays hidden there.</summary>
    internal static bool CanDisplay(string language) =>
        !OperatingSystem.IsBrowser() || !language.StartsWith("ar", StringComparison.OrdinalIgnoreCase);

    internal static (string, string)[] Languages() => new[]
    {
        ("en", Language.menu_language_en), ("ru-RU", Language.menu_language_ru), ("ar-BH", Language.menu_language_ar),
        ("zh-Hans", Language.menu_language_zh), ("pl-PL", Language.menu_language_pl), ("de-DE", Language.menu_language_de),
        ("pt-BR", Language.menu_language_pt), ("es-ES", Language.menu_language_es), ("fr-FR", Language.menu_language_fr),
        ("it-IT", Language.menu_language_it), ("ja-JP", Language.menu_language_ja), ("ko-KR", Language.menu_language_ko),
        ("zh-Hant", Language.menu_language_zh_hant)
    }.Where(language => CanDisplay(language.Item1)).ToArray();

    private void SelectAll()
    {
        if (_current is not { } doc) return;
        using var operation = doc.Session.EnterMutation();
        var before = SelectionHistoryState.Capture(doc.Selection);
        doc.Selection.SetRectangle(new(0, 0), new(doc.World.TilesWide - 1, doc.World.TilesHigh - 1));
        doc.UndoManager.RecordSelectionChange(doc.Selection, before, TimeSpan.Zero);
    }

    private void CopySelection(bool cut)
    {
        if (_current is not { Selection.IsActive: true } doc) return;
        var item = ClipboardPanel.CopySelection(doc, cut);
        item.Name = doc.World.Title;
        doc.Schematics.Add(item);
        doc.SelectedSchematic = item;
        doc.OpenPanel(SidebarTab.Clipboard);
    }

    private async void OpenClicked(object? sender, RoutedEventArgs e) => await RunAsync(OpenDialogAsync);
    private async void CheckForUpdates(object? sender, RoutedEventArgs e)
    {
        if (_portableUpdate != null) await LaunchAsync(_portableUpdate.Download.AbsoluteUri);
        else await RunAsync(CheckForUpdatesAsync);
    }
    private Task CheckForUpdatesAsync() => DesktopStartup.CheckForUpdatesAsync(this, Model);
    private Task LaunchAsync(string url) => RunAsync(() => PlatformHost.Current.TryLaunchUrlAsync(url));

    private async void DropWorld(object? sender, DragEventArgs e)
    {
        if (e.DataTransfer.TryGetFiles()?.FirstOrDefault()?.TryGetLocalPath() is { } path)
            await RunAsync(() => OpenPathAsync(path));
    }

    private async Task ResizeAsync(bool crop)
    {
        if (_current is not { } doc || !Model.CanEdit) return;
        Model.ToolSelection.FinishGesture();
        var world = crop ? await WorldPanels.ExpandWorldDialog.CropAsync(this, doc)
                         : await WorldPanels.ExpandWorldDialog.ShowAsync(this, doc);
        if (world == null) return;
        if (!await ConfirmRecordingAsync()) return;
        var resized = new DocumentViewModel(world, Model.ToolSelection, Model.ToolSelection.TilePicker);
        resized.MarkModified();
        Model.ReplaceDocument(resized);
    }

    private async Task NewWorldAsync()
    {
        if (!Model.IsIdle || !await CanReplaceAsync()) return;
        if (await WorldPanels.NewWorldDialog.ShowAsync(this, canGenerateOres: true) is not { } world) return;
        var doc = new DocumentViewModel(world, Model.ToolSelection, Model.ToolSelection.TilePicker);
        doc.MarkModified();
        Model.ReplaceDocument(doc);
        if (world.GenerateOres)
        {
            using var operation = doc.TryBeginOperation(Language.plugin_ore_title);
            if (operation != null) await Plugins.TerrainDialogs.GenerateOreAsync(this, doc);
        }
    }

    internal async Task OpenDialogAsync()
    {
        var (handled, pickedPath) = await PlatformHost.Current.TryPickOpenWorldAsync(this);
        if (handled)
        {
            if (pickedPath == string.Empty) await NewWorldAsync();
            else if (pickedPath != null) await OpenPathAsync(pickedPath);
            return;
        }
        var path = await Inspect.WorldExplorerDialog.ShowAsync(this, Model.Preferences);
        if (path == string.Empty) await NewWorldAsync();
        else if (path != null) await OpenPathAsync(path);
    }

    public async Task OpenPathAsync(string path)
    {
        if (!Model.IsIdle || !await CanReplaceAsync()) return;
        try { await Model.LoadWorldCoreAsync(path, unattended: false); }
        catch (Exception ex)
        {
            await DialogService.MessageAsync(this, Language.common_error, string.Format(Language.dialog_world_read_error,
                MainWindowViewModel.DisplayVersion, WorldConfiguration.CompatibleVersion, Language.common_not_determined, ex.Message));
        }
    }

    private async Task<bool> SaveAsync(bool choose, SaveTarget? target = null)
    {
        if (_current is not { } doc || !Model.CanEdit) return false;
        var (handled, saved) = await PlatformHost.Current.TrySaveWorldAsync(this, doc, choose, target);
        if (handled) return saved;
        string? path = doc.FilePath;
        bool saveAs = choose || !DocumentService.CanSaveInPlace(doc);
        if (saveAs)
        {
            var types = new List<FilePickerFileType> { WorldType };
            var versions = new Dictionary<string, SaveTarget>();
            if (target == null)
            {
                var phone = Language.ResourceManager.GetString("dialog_windows_phone_world", Language.Culture)!;
                types.Add(new(phone) { Patterns = ["*.world"] });
                versions[phone] = new(0, true, WinPhone: true);
                var format = Language.ResourceManager.GetString("dialog_versioned_world", Language.Culture)!;
                foreach (var (version, id) in WorldConfiguration.SaveConfiguration.GameVersionToSaveVersion
                    .OrderByDescending(pair => pair.Key, DottedVersionComparer.Instance))
                {
                    string label = string.Format(format, version);
                    versions[label] = new((int)id, true);
                    types.Add(new(label) { Patterns = ["*.wld"] });
                }
            }
            var result = await StorageProvider.SaveFilePickerWithResultAsync(new()
            {
                Title = Language.dialog_save_world_as, DefaultExtension = "wld",
                SuggestedFileName = string.Join("-", doc.World.Title.Split(Path.GetInvalidFileNameChars())),
                FileTypeChoices = types, ShowOverwritePrompt = true
            });
            path = result.File?.TryGetLocalPath();
            if (path == null)
            {
                DesktopDiagnostics.Info("world.save-as", "status=cancelled");
                return false;
            }
            if (result.SelectedFileType is { } chosen && versions.TryGetValue(chosen.Name, out var selected))
                target = selected;
        }
        try
        {
            var save = saveAs ? WorldSave.SaveAs(doc.Session, path!, target) : WorldSave.InPlace(doc.Session, target);
            if (save.ChangedPath is string changedPath &&
                !await DialogService.ConfirmAsync(this, Language.dialog_world_modified_title,
                    string.Format(Language.dialog_world_modified_prompt, changedPath)))
            {
                DesktopDiagnostics.Info("world.save", "status=overwrite-declined");
                return false;
            }
            if (Model.SelectedDocument != doc || !Model.CanEdit) return false;
            await Model.SaveAsync(save);
            return true;
        }
        catch (Exception ex)
        {
            await DialogService.MessageAsync(this, Language.common_error, string.Format(Language.dialog_world_save_failed, ex.Message));
            return false;
        }
    }

    private async Task<bool> CanReplaceAsync()
    {
        Model.ToolSelection.FinishGesture();
        if (!await ConfirmRecordingAsync()) return false;
        if (_current?.IsModified != true) return true;
        var answer = await DialogService.ShowAsync(this, Language.dialog_unsaved_title, Language.dialog_unsaved_content,
            Language.common_save, Language.dialog_dont_save, Language.common_cancel);
        return answer == 1 || (answer == 0 && await SaveAsync(false));
    }

    private async void ConfirmClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_confirmed || DataContext == null) return;
        Model.ToolSelection.FinishGesture();
        if (Model.IsIdle && _current?.IsModified != true && !SidebarView.HasUnsavedChanges && !HasRecording && Model.McpServer == null) return;
        e.Cancel = true;
        if (_closing || !Model.IsIdle) return;
        _closing = true;
        try
        {
            if (await CanReplaceAsync() && await SidebarView.ConfirmDiscardAsync(this))
            {
                await Model.ShutdownMcpAsync();
                _confirmed = true;
                Close();
            }
        }
        finally { _closing = false; }
    }
}
