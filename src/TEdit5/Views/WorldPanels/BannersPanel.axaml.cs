using Avalonia.Controls;
using Avalonia.Interactivity;
using TEdit5.ViewModels.WorldPanels;
using System;
using Avalonia.Platform.Storage;
using TEdit.Properties;
using TEdit5.Services;

namespace TEdit5.Views.WorldPanels;

public partial class BannersPanel : UserControl
{
    public BannersPanel() => InitializeComponent();

    private BannersViewModel Model => (BannersViewModel)DataContext!;

    private void Sort(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: NpcColumn column }) Model.Sort(column);
    }

    private void OnLoaded(object? sender, RoutedEventArgs e) => Model.RefreshKills();

    private async void Import(object? sender, RoutedEventArgs e)
    {
        ImportError.IsVisible = false;
        if (TopLevel.GetTopLevel(this) is not { } owner) return;
        string path = "";
        try
        {
            // In the browser, choosing the files copies them in, which can fail.
            var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = Language.dialog_import_banners,
                FileTypeFilter = [new FilePickerFileType(Language.world_explorer_col_file) { Patterns = ["*.wld"] }]
            });
            if (files.Count == 0 || files[0].TryGetLocalPath() is not { } chosen) return;
            path = chosen;
            if (!await DialogService.ConfirmAsync(this, Language.dialog_import_banners_title, Language.dialog_import_banners_prompt))
                return;
            Model.Import(path);
        }
        catch (Exception ex)
        {
            ImportError.Text = path.Length == 0 ? ex.Message : string.Format(Language.dialog_import_banners_error, path, ex.Message);
            ImportError.IsVisible = true;
        }
    }

    private async void MaxOut(object? sender, RoutedEventArgs e)
    {
        if (await DialogService.ConfirmAsync(this, Language.dialog_max_banners_title, Language.dialog_max_banners_prompt))
            Model.SetAll(9999);
    }

    private async void Reset(object? sender, RoutedEventArgs e)
    {
        if (await DialogService.ConfirmAsync(this, Language.dialog_reset_banners_title, Language.dialog_reset_banners_prompt))
            Model.SetAll(0);
    }

    private async void Save(object? sender, RoutedEventArgs e)
    {
        if (await DialogService.ConfirmAsync(this, Language.dialog_save_banners_title, Language.dialog_save_banners_prompt))
            Model.Save();
    }
}
