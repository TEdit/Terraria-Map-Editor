using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using TEdit.Properties;
using TEdit.ViewModel;
using TEdit5.Services;
using TEdit5.ViewModels.Inspect;

namespace TEdit5.Views.Inspect;

public partial class WorldExplorerDialog : Window
{
    private readonly CancellationTokenSource _closed = new();
    private WorldExplorerViewModel Model => (WorldExplorerViewModel)DataContext!;

    public WorldExplorerDialog() : this(new WorldExplorerViewModel()) { }

    internal WorldExplorerDialog(WorldExplorerViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        // A folder path is cut short. The browser shows an instruction there, which must stay readable.
        if (OperatingSystem.IsBrowser()) Location.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
        SizeChanged += (_, _) => FitPreview();
        PreviewPanel.PropertyChanged += (_, args) =>
        {
            if (args.Property == IsVisibleProperty) FitPreview();
        };
        Opened += async (_, _) => await Model.RefreshAsync(_closed.Token);
        Closed += (_, _) => { _closed.Cancel(); _closed.Dispose(); model.ClearPreview(); };
    }

    public static Task<string?> ShowAsync(Window owner, EditorPreferences preferences,
        string? folderOverride = null, Func<CancellationToken, Task>? beforeScanAsync = null,
        Func<string, (string DisplayPath, string? SourceLabel)?>? displayPathResolver = null,
        Func<string?>? displayFolderResolver = null) =>
        new WorldExplorerDialog(new WorldExplorerViewModel(folderOverride ?? preferences.WorldFolder, null,
            new WorldCache(DocumentService.BackupDirectory, DocumentService.AutosaveDirectory),
            preferences, TEdit.DependencyChecker.GetAllSteamCloudWorldPaths, beforeScanAsync,
            displayPathResolver, displayFolderResolver)).ShowDialog<string?>(owner);

    private async void Refresh(object? sender, RoutedEventArgs e) => await Model.RefreshAsync(_closed.Token);

    private void FitPreview()
    {
        bool compact = ClientSize.Height < 540;
        Results.IsVisible = !compact || !PreviewPanel.IsVisible;
        Grid.SetRow(PreviewPanel, compact ? 0 : 1);
        PreviewPanel.Height = compact ? double.NaN : Math.Min(230, ClientSize.Height - 390);
        BackupList.MaxHeight = compact ? 70 : 110;
    }

    private async void Preview(object? sender, RoutedEventArgs e)
    {
        switch ((sender as Button)?.DataContext)
        {
            case WorldEntryViewModel { IsMissing: false } world:
                WorldList.SelectedItem = world;
                BackupList.SelectedIndex = -1;
                await Model.GeneratePreviewAsync(world.FilePath);
                break;
            case BackupEntryViewModel backup:
                BackupList.SelectedItem = backup;
                await Model.GeneratePreviewAsync(backup.FilePath);
                break;
        }
    }

    private void ClosePreview(object? sender, RoutedEventArgs e) => Model.ClearPreview();

    private async void ClearCache(object? sender, RoutedEventArgs e)
    {
        var token = _closed.Token;
        string? result = await Model.ClearCacheAsync(async message =>
            await DialogService.ShowAsync(this, Language.dialog_clear_cache_title, message,
                Language.dialog_clear_cache_button, Language.common_cancel) == 0, token);
        if (result != null && !token.IsCancellationRequested)
            await DialogService.MessageAsync(this, Language.dialog_cache_cleared_title, result);
    }

    private async void Browse(object? sender, RoutedEventArgs e)
    {
        try
        {
            var (handled, pickedPath) = await PlatformHost.Current.TryBrowseWorldFileAsync(this);
            if (handled)
            {
                if (pickedPath != null) Choose(pickedPath);
                return;
            }
            var folder = Directory.Exists(Model.CurrentFolder)
                ? await StorageProvider.TryGetFolderFromPathAsync(new Uri(Model.CurrentFolder)) : null;
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = Language.dialog_open_world_file,
                SuggestedStartLocation = folder,
                FileTypeFilter =
                [
                    new(Language.dialog_open_world_file) { Patterns = ["*.wld", "*.world"] },
                    new(Language.backup_type_generic) { Patterns = ["*.bak", "*.bak2", "*.TEdit", "*.TEdit.*", "*.autosave"] }
                ]
            });
            if (files.FirstOrDefault()?.TryGetLocalPath() is { } path) Choose(path);
        }
        catch (Exception ex) { Message.Text = ex.Message; }
    }

    private async void CopyGameFolder(object? sender, RoutedEventArgs e)
    {
        if (Model.GameFolder is not { } folder) return;
        try
        {
            if (Clipboard is not { } clipboard) throw new InvalidOperationException(folder);
            await clipboard.SetTextAsync(folder);
            // The dialogs of macOS and of most Linux desktops take a typed path only after this shortcut.
            string keys = folder.StartsWith('%') ? "" : folder.Contains("/Library/") ? " (\u2318\u21E7G)" : " (Ctrl+L)";
            Message.Text = string.Format(Language.browser_world_folder_copied, folder) + keys;
        }
        // A page may be refused the clipboard. The path is then shown, to be typed.
        catch (Exception) { Message.Text = folder; }
    }

    private void Favorite(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: WorldEntryViewModel world }) Model.ToggleFavorite(world);
    }

    private async void OpenFolder(object? sender, RoutedEventArgs e)
    {
        var path = (sender as Button)?.DataContext switch
        {
            WorldEntryViewModel world => world.FilePath,
            BackupEntryViewModel backup => backup.FilePath,
            _ => null
        };
        if (Path.GetDirectoryName(path) is not { } folder) return;
        try
        {
            if (!await Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(folder)))
                Message.Text = $"{Language.common_error} · {folder}";
        }
        catch (Exception ex) { Message.Text = ex.Message; }
    }

    private async void CreateBackup(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: WorldEntryViewModel world }) await Model.CreateBackupAsync(world);
    }

    private void ShowBackups(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: WorldEntryViewModel world })
        {
            Model.SelectedWorld = world;
            BackupList.SelectedIndex = -1;
            BackupList.Focus();
        }
    }

    private void ChooseBackup(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: BackupEntryViewModel backup }) Choose(backup.FilePath);
    }

    private async void DeleteBackup(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: BackupEntryViewModel backup } &&
            await DialogService.ShowAsync(this, Language.dialog_confirm_delete_title, Model.BackupPrompt(backup),
                Language.common_delete, Language.common_cancel) == 0)
            Model.DeleteConfirmedBackup(backup);
    }

    private void WorldChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (BackupList == null) return;
        Model.ClearPreview();
        BackupList.SelectedIndex = -1;
        UpdateSelection();
    }

    private void BackupChanged(object? sender, SelectionChangedEventArgs e)
    {
        Model.ClearPreview();
        UpdateSelection();
    }

    private void UpdateSelection()
    {
        if (OpenButton == null) return;
        var world = WorldList.SelectedItem as WorldEntryViewModel;
        var backup = BackupList.SelectedItem as BackupEntryViewModel;
        OpenButton.IsEnabled = world is { IsMissing: false } || backup != null;
        Message.Text = Model.ResolveDisplayPath(backup?.FilePath ?? world?.FilePath);
    }

    private void NewWorld(object? sender, RoutedEventArgs e) => Close(string.Empty);
    private void Cancel(object? sender, RoutedEventArgs e) => Close(null);

    private void OpenWorld(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: WorldEntryViewModel { IsMissing: false } world }) Choose(world.FilePath);
    }

    private void OpenBackup(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: BackupEntryViewModel backup }) Choose(backup.FilePath);
    }

    private void OpenSelected(object? sender, RoutedEventArgs e)
    {
        if (BackupList.SelectedItem is BackupEntryViewModel backup) Choose(backup.FilePath);
        else if (WorldList.SelectedItem is WorldEntryViewModel { IsMissing: false } world) Choose(world.FilePath);
    }

    private void Choose(string path)
    {
        if (Model.IsLoading) return;
        if (File.Exists(path)) Close(path);
        else Message.Text = $"{Language.world_explorer_modified_missing} {path}";
    }
}
