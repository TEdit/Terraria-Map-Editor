using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using TEdit.Properties;
using TEdit.Terraria.Player;
using TEdit5.Services;
using TEdit5.ViewModels.Inspect;
using TEdit5.ViewModels.Player;

namespace TEdit5.Views.Player;

public partial class PlayerEditorPanel : UserControl
{
    private static FilePickerFileType FileType => new(Language.player_editor_tooltip) { Patterns = ["*.plr"] };

    private static async Task<IStorageFolder?> PlayersFolderAsync(Window owner)
    {
        var path = Path.Combine(Path.GetDirectoryName(WorldExplorerViewModel.DefaultWorldFolder())!, "Players");
        return Directory.Exists(path) ? await owner.StorageProvider.TryGetFolderFromPathAsync(path) : null;
    }

    public PlayerEditorPanel()
    {
        DataContext = null;
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            Editor.IsVisible = DataContext is PlayerEditorViewModel;
            FitPanes();
        };
        SizeChanged += (_, _) => FitPanes();
        PlayerViewport.SizeChanged += (_, _) => FitPanes();
    }

    private bool _showAppearance;

    private void SwitchPlayerPane(object? sender, RoutedEventArgs args)
    {
        _showAppearance = !_showAppearance;
        FitPanes();
        PlayerViewport.Offset = default;
    }

    private void FitPanes()
    {
        // Keep the existing controls alive so changing panes or resizing never loses edits.
        bool compact = Bounds.Height < 580 && Editor.IsVisible;
        SwitchPane.IsVisible = compact;
        AppearanceViewport.IsVisible = !compact || _showAppearance;
        Tabs.IsVisible = !compact || !_showAppearance;
        PaneLabel.Text = _showAppearance ? (Tabs.SelectedItem as TabItem)?.Header?.ToString()
            : Language.player_editor_name + " / " + Language.player_editor_appearance_colors;
        // Keep room for a 200-pixel inventory list plus the tab headers and editing actions.
        double height = PlayerViewport.Bounds.Height;
        AppearanceViewport.MaxHeight = compact ? height : Math.Max(150, height - 400);
        PlayerBody.MinHeight = Tabs.IsVisible ? 300 : 0;
    }

    private void FitAppearance(object? sender, SizeChangedEventArgs args)
    {
        bool narrow = args.NewSize.Width < 280;
        Grid.SetRow(AppearanceFields, narrow ? 1 : 0);
        Grid.SetColumn(AppearanceFields, narrow ? 0 : 1);
        Grid.SetColumnSpan(AppearanceFields, narrow ? 2 : 1);
    }

    public bool IsModified => DataContext is PlayerEditorViewModel { IsModified: true };

    public async Task<bool> ConfirmDiscardAsync(Window owner) =>
        !IsModified || await DialogService.ConfirmAsync(owner, Language.player_editor_tooltip,
            Language.ResourceManager.GetString("player_editor_discard_changes")!);

    private async void OpenPlayer(object? sender, RoutedEventArgs args)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner) return;
        try
        {
            var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = Language.player_editor_load,
                FileTypeFilter = [FileType, FilePickerFileTypes.All],
                SuggestedStartLocation = await PlayersFolderAsync(owner),
                AllowMultiple = false
            });
            if (files.Count != 1 || files[0].TryGetLocalPath() is not { } path) return;
            if (await ConfirmDiscardAsync(owner))
                DataContext = PlayerEditorViewModel.Load(path);
        }
        catch (Exception ex)
        {
            await DialogService.MessageAsync(owner, Language.common_error, string.Format(Language.player_editor_error_load, ex.Message));
        }
    }

    private async void SavePlayer(object? sender, RoutedEventArgs args)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner || DataContext is not PlayerEditorViewModel player) return;
        try
        {
            await player.SaveWithConfirmationAsync(player.FilePath, (title, message) => DialogService.ConfirmAsync(owner, title, message));
        }
        catch (Exception ex)
        {
            await DialogService.MessageAsync(owner, Language.common_error, string.Format(Language.player_editor_error_save, ex.Message));
        }
    }

    private async void ColorAction(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: PlayerColor color } button) return;
        if (button.Tag is not string action) { color.Randomize(); return; }
        if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
        try
        {
            if (action == "Copy") await clipboard.SetTextAsync(color.Hex);
            else if (await clipboard.TryGetTextAsync() is { } hex) color.Hex = hex;
        }
        catch (Exception ex)
        {
            await DialogService.MessageAsync(this, Language.common_error, ex.Message);
        }
    }

    private async void SaveCopy(object? sender, RoutedEventArgs args)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner || DataContext is not PlayerEditorViewModel player) return;
        try
        {
            var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = Language.player_editor_save_as,
                SuggestedStartLocation = await PlayersFolderAsync(owner),
                SuggestedFileName = Path.GetFileName(player.FilePath),
                DefaultExtension = "plr",
                FileTypeChoices = [FileType, FilePickerFileTypes.All],
                ShowOverwritePrompt = false // The editor confirms the exact file version below.
            });
            if (file?.TryGetLocalPath() is { } path)
                await player.SaveWithConfirmationAsync(path, (title, message) => DialogService.ConfirmAsync(owner, title, message));
        }
        catch (Exception ex)
        {
            await DialogService.MessageAsync(owner, Language.common_error, string.Format(Language.player_editor_error_save, ex.Message));
        }
    }

    private void ClearBuff(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: PlayerBuff buff }) return;
        buff.Type = 0;
        buff.Time = 0;
    }
}
