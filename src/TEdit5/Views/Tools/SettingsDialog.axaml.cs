using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using TEdit.Properties;
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Tools;

namespace TEdit5.Views.Tools;

public partial class SettingsDialog : Window
{
    public SettingsDialog() : this(null) { }

    internal SettingsDialog(MainWindowViewModel? model)
    {
        _ownerModel = model;
        InitializeComponent();
        Folder.PlaceholderText = ViewModels.Inspect.WorldExplorerViewModel.DefaultWorldFolder();
        InitializeMcp();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is not SettingsViewModel vm) return;
            BuildCategories(vm);
            void RefreshPicker() => PanelPicker.Content = ActivityBar.Picker(vm.Sidebar, allowOpen: false);
            vm.Sidebar.Changed += RefreshPicker;
            RefreshPicker();
            Closed += (_, _) => vm.Sidebar.Changed -= RefreshPicker;
        };
        Opened += (_, _) => SearchBox.Focus();
    }

    public static async Task ShowAsync(Window owner, MainWindowViewModel model)
    {
        var vm = new SettingsViewModel(model.Preferences, MainWindow.Languages());
        var dialog = new SettingsDialog(model) { DataContext = vm };
        var settings = model.Preferences;
        var paths = (settings.TerrariaPath, settings.SteamWorkshopPath, settings.ModFolder);
        if (!await dialog.ShowDialog<bool>(owner) || !vm.Apply(model)) return;
        settings.Save();
        try
        {
            if (paths != (settings.TerrariaPath, settings.SteamWorkshopPath, settings.ModFolder))
                AppTextures.Start(settings);
            else if (vm.RefreshTextures)
                await Task.WhenAll(AppTextures.RefreshAsync(), AppTextures.RefreshModsAsync());
        }
        catch (Exception error)
        {
            await DialogService.MessageAsync(owner, Language.common_error, error.Message);
        }
    }

    private async void Browse(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not SettingsViewModel vm) return;
        if (await BrowseFolderAsync(Language.settings_worlds_path, Folder) is { } path) vm.WorldFolder = path;
    }

    internal static string? ExistingFolder(string? configured, string? fallback)
    {
        foreach (var candidate in new[] { configured?.Trim(), fallback })
            if (!string.IsNullOrEmpty(candidate) && Path.IsPathFullyQualified(candidate) && Directory.Exists(candidate))
                return candidate;
        return null;
    }

    private async Task<string?> BrowseFolderAsync(string title, TextBox field)
    {
        try
        {
            var initial = ExistingFolder(field.Text, field.PlaceholderText);
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = title,
                SuggestedStartLocation = initial == null ? null : await StorageProvider.TryGetFolderFromPathAsync(initial),
                AllowMultiple = false
            });
            return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
        }
        catch (Exception ex)
        {
            await DialogService.MessageAsync(this, Language.common_error, ex.Message);
            return null;
        }
    }

    private void Cancel(object? sender, RoutedEventArgs args) => Close(false);
}
