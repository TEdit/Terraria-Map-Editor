using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using TEdit.Properties;
using TEdit.ViewModel;
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Tools;
using TEdit5.Views;
using TEdit5.Views.Tools;

namespace TEdit5.Tests.Tools;

public class SettingsDialogTests
{
    [AvaloniaFact]
    public void CompactSettingsSlidersShowValuesAndEditOnlyTheDraft()
    {
        var preferences = new EditorPreferences();
        var draft = new SettingsViewModel(preferences, MainWindow.Languages());
        var dialog = new SettingsDialog { DataContext = draft, Width = 400, Height = 400 };
        try
        {
            dialog.Show();
            dialog.SetRenderScaling(1.25);
            draft.Search = Language.settings_window_launch_mode_desc;
            Assert.True(draft.ShowStartup);
            foreach (var (label, step, value) in new[] { (Language.settings_max_backups, 1, 21),
                (Language.settings_texture_zoom, 1, 8), (Language.settings_darken_amount, 10, 70) })
            {
                draft.Search = label;
                dialog.UpdateLayout();
                var slider = Assert.Single(dialog.GetVisualDescendants().OfType<Slider>(),
                    s => Avalonia.Automation.AutomationProperties.GetName(s) == label);
                Assert.True(slider.IsEffectivelyVisible);
                Assert.True(slider.Bounds.Width > 120);
                Assert.Equal(step, slider.TickFrequency);
                slider.SetCurrentValue(Slider.ValueProperty, (double)value);
                var row = Assert.IsType<DockPanel>(slider.Parent);
                Assert.Equal(value.ToString(), Assert.Single(row.Children.OfType<TextBlock>()).Text);
            }
            Assert.Equal(21, draft.MaxBackups);
            Assert.Equal(8, draft.Layers.TextureVisibilityZoomLevel);
            Assert.Equal(70, draft.Layers.FilterDarkenAmount);
            Assert.Equal(10, preferences.MaxBackups);
            Assert.Equal(6, preferences.Layers.TextureVisibilityZoomLevel);
            Assert.Equal(60, preferences.Layers.FilterDarkenAmount);
        }
        finally { dialog.Close(); }
    }

    [AvaloniaFact]
    public void ApplyCommitsOnlyEditablePreferencesAndRefreshesTheRail()
    {
        var preferences = new EditorPreferences { PanelWidth = 387 };
        using var model = new MainWindowViewModel(new DocumentService(), new ToolSelectionViewModel([]), preferences);
        var settings = new SettingsViewModel(preferences, MainWindow.Languages())
        {
            ShowExplorerOnStart = false,
            WorldFolder = Path.GetTempPath()
        };

        settings.SelectedLanguage = settings.Languages.Single(item => item.Code == "ja-JP");
        Assert.True(settings.LanguageChanged);
        settings.Sidebar.Show(SidebarTab.Filter, false);
        settings.Sidebar.Move(SidebarTab.Find, 0);
        Assert.Empty(preferences.PanelOrder);
        Assert.Empty(preferences.Hidden);
        Assert.True(preferences.ShowExplorerOnStart);
        Assert.Null(preferences.Language);

        int changes = 0;
        model.Sidebar.Changed += () => changes++;
        Assert.True(settings.Apply(model));
        Assert.Equal(-1, preferences.Telemetry);
        Assert.Equal(1, changes);
        Assert.Equal("ja-JP", preferences.Language);
        Assert.Equal(Path.GetTempPath(), preferences.WorldFolder);
        Assert.False(preferences.ShowExplorerOnStart);
        Assert.Equal(387, preferences.PanelWidth);
        Assert.Contains(SidebarTab.Filter, preferences.Hidden);
        Assert.Equal(SidebarTab.Find, model.Sidebar.Shortcuts.First().Id);

        settings.Sidebar.Show(SidebarTab.Filter, true);
        Assert.Contains(SidebarTab.Filter, preferences.Hidden);
    }

    [AvaloniaFact]
    public void MissingFolderPreventsPartialSaveAndBlankRestoresDefault()
    {
        using var model = new MainWindowViewModel(new DocumentService(), new ToolSelectionViewModel([]));
        var settings = new SettingsViewModel(model.Preferences, MainWindow.Languages())
        {
            WorldFolder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString()),
            ShowExplorerOnStart = false
        };
        Assert.False(settings.CanSave);
        Assert.False(settings.Apply(model));
        Assert.True(model.Preferences.ShowExplorerOnStart);
        settings.WorldFolder = "   ";
        Assert.True(settings.Apply(model));
        Assert.Null(model.Preferences.WorldFolder);
    }

    [AvaloniaFact]
    public void LayerDraftDoesNotAffectLiveVisibilityUntilSave()
    {
        using var model = new MainWindowViewModel(new DocumentService(), new ToolSelectionViewModel([]));
        model.ToolSelection.Layers.ShowBlueWires = false;
        var settings = new SettingsViewModel(model.Preferences, MainWindow.Languages());
        Assert.False(settings.Layers.ShowAllWires);
        Assert.All(settings.Categories.Values.SelectMany(list => list), row => Assert.False(string.IsNullOrWhiteSpace(row.Label)));
        settings.Search = Language.settings_show_all_wires;
        Assert.False(settings.NoResults);
        Assert.True(settings.HasMatches(Language.settings_category_layers));
        settings.Layers.ShowAllWires = true;
        settings.Layers.TextureVisibilityZoomLevel = 7;
        Assert.False(model.ToolSelection.Layers.ShowBlueWires);
        Assert.True(settings.Apply(model));
        Assert.True(model.ToolSelection.Layers.ShowAllWires);
        Assert.Equal(7, model.Preferences.Layers.TextureVisibilityZoomLevel);
    }

    [AvaloniaFact]
    public async Task SearchUsesTranslatedLabelsAndCancelDiscardsTheDraft()
    {
        var owner = new Window();
        owner.Show();
        try
        {
            var preferences = new EditorPreferences();
            var settings = new SettingsViewModel(preferences, MainWindow.Languages());
            var dialog = new SettingsDialog { DataContext = settings };
            Task<bool> result = dialog.ShowDialog<bool>(owner);
            settings.Search = Language.settings_worlds_path;
            Assert.True(settings.ShowPaths);
            Assert.False(settings.ShowGeneral);
            settings.Search = Language.sidebar_palette_tooltip;
            Assert.True(settings.ShowPanels);
            settings.Search = string.Empty;
            settings.Sidebar.Show(SidebarTab.Filter, false);
            settings.ShowExplorerOnStart = false;
            var cancel = dialog.GetVisualDescendants().OfType<Button>()
                .Single(button => Equals(button.Content, Language.settings_cancel));
            cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(await result);
            Assert.Empty(preferences.Hidden);
            Assert.True(preferences.ShowExplorerOnStart);
        }
        finally
        {
            owner.Close();
        }
    }
}
