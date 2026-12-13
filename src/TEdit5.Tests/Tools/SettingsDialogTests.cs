using Avalonia.Controls;
using Avalonia.Headless;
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
    [Test, TestExecutor<HeadlessExecutor>]
    public async Task CompactSettingsSlidersShowValuesAndEditOnlyTheDraft()
    {
        var preferences = new EditorPreferences();
        var draft = new SettingsViewModel(preferences, MainWindow.Languages());
        var dialog = new SettingsDialog { DataContext = draft, Width = 400, Height = 400 };
        try
        {
            dialog.Show();
            dialog.SetRenderScaling(1.25);
            draft.Search = Language.settings_window_launch_mode_desc;
            await Assert.That(draft.ShowStartup).IsTrue();
            foreach (var (label, step, value) in new[] { (Language.settings_max_backups, 1, 21),
                (Language.settings_texture_zoom, 1, 8), (Language.settings_darken_amount, 10, 70) })
            {
                draft.Search = label;
                dialog.UpdateLayout();
                var slider = dialog.GetVisualDescendants().OfType<Slider>().Where(s => Avalonia.Automation.AutomationProperties.GetName(s) == label).ShouldHaveSingleItem();
                await Assert.That(slider.IsEffectivelyVisible).IsTrue();
                await Assert.That(slider.Bounds.Width > 120).IsTrue();
                await Assert.That(slider.TickFrequency).IsEqualTo(step);
                slider.SetCurrentValue(Slider.ValueProperty, (double)value);
                var row = slider.Parent.ShouldBeOfType<DockPanel>();
                await Assert.That(row.Children.OfType<TextBlock>().ShouldHaveSingleItem().Text).IsEqualTo(value.ToString());
            }
            await Assert.That(draft.MaxBackups).IsEqualTo(21);
            await Assert.That(draft.Layers.TextureVisibilityZoomLevel).IsEqualTo(8);
            await Assert.That(draft.Layers.FilterDarkenAmount).IsEqualTo(70);
            await Assert.That(preferences.MaxBackups).IsEqualTo(10);
            await Assert.That(preferences.Layers.TextureVisibilityZoomLevel).IsEqualTo(6);
            await Assert.That(preferences.Layers.FilterDarkenAmount).IsEqualTo(60);
        }
        finally { dialog.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task ApplyCommitsOnlyEditablePreferencesAndRefreshesTheRail()
    {
        var preferences = new EditorPreferences { PanelWidth = 387 };
        using var model = new MainWindowViewModel(new DocumentService(), new ToolSelectionViewModel([]), preferences);
        var settings = new SettingsViewModel(preferences, MainWindow.Languages())
        {
            ShowExplorerOnStart = false,
            WorldFolder = Path.GetTempPath()
        };

        settings.SelectedLanguage = settings.Languages.Single(item => item.Code == "ja-JP");
        await Assert.That(settings.LanguageChanged).IsTrue();
        settings.Sidebar.Show(SidebarTab.Filter, false);
        settings.Sidebar.Move(SidebarTab.Find, 0);
        await Assert.That(preferences.PanelOrder).IsEmpty();
        await Assert.That(preferences.Hidden).IsEmpty();
        await Assert.That(preferences.ShowExplorerOnStart).IsTrue();
        await Assert.That(preferences.Language).IsNull();

        int changes = 0;
        model.Sidebar.Changed += () => changes++;
        await Assert.That(settings.Apply(model)).IsTrue();
        await Assert.That(preferences.Telemetry).IsEqualTo(-1);
        await Assert.That(changes).IsEqualTo(1);
        await Assert.That(preferences.Language).IsEqualTo("ja-JP");
        await Assert.That(preferences.WorldFolder).IsEqualTo(Path.GetTempPath());
        await Assert.That(preferences.ShowExplorerOnStart).IsFalse();
        await Assert.That(preferences.PanelWidth).IsEqualTo(387);
        await Assert.That(preferences.Hidden).Contains(SidebarTab.Filter);
        await Assert.That(model.Sidebar.Shortcuts.First().Id).IsEqualTo(SidebarTab.Find);

        settings.Sidebar.Show(SidebarTab.Filter, true);
        await Assert.That(preferences.Hidden).Contains(SidebarTab.Filter);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task MissingFolderPreventsPartialSaveAndBlankRestoresDefault()
    {
        using var model = new MainWindowViewModel(new DocumentService(), new ToolSelectionViewModel([]));
        var settings = new SettingsViewModel(model.Preferences, MainWindow.Languages())
        {
            WorldFolder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString()),
            ShowExplorerOnStart = false
        };
        await Assert.That(settings.CanSave).IsFalse();
        await Assert.That(settings.Apply(model)).IsFalse();
        await Assert.That(model.Preferences.ShowExplorerOnStart).IsTrue();
        settings.WorldFolder = "   ";
        await Assert.That(settings.Apply(model)).IsTrue();
        await Assert.That(model.Preferences.WorldFolder).IsNull();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task LayerDraftDoesNotAffectLiveVisibilityUntilSave()
    {
        using var model = new MainWindowViewModel(new DocumentService(), new ToolSelectionViewModel([]));
        model.ToolSelection.Layers.ShowBlueWires = false;
        var settings = new SettingsViewModel(model.Preferences, MainWindow.Languages());
        await Assert.That(settings.Layers.ShowAllWires).IsFalse();
        foreach (var row in settings.Categories.Values.SelectMany(list => list)) string.IsNullOrWhiteSpace(row.Label).ShouldBeFalse();
        settings.Search = Language.settings_show_all_wires;
        await Assert.That(settings.NoResults).IsFalse();
        await Assert.That(settings.HasMatches(Language.settings_category_layers)).IsTrue();
        settings.Layers.ShowAllWires = true;
        settings.Layers.TextureVisibilityZoomLevel = 7;
        await Assert.That(model.ToolSelection.Layers.ShowBlueWires).IsFalse();
        await Assert.That(settings.Apply(model)).IsTrue();
        await Assert.That(model.ToolSelection.Layers.ShowAllWires).IsTrue();
        await Assert.That(model.Preferences.Layers.TextureVisibilityZoomLevel).IsEqualTo(7);
    }

    [Test, TestExecutor<HeadlessExecutor>]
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
            await Assert.That(settings.ShowPaths).IsTrue();
            await Assert.That(settings.ShowGeneral).IsFalse();
            settings.Search = Language.sidebar_palette_tooltip;
            await Assert.That(settings.ShowPanels).IsTrue();
            settings.Search = string.Empty;
            settings.Sidebar.Show(SidebarTab.Filter, false);
            settings.ShowExplorerOnStart = false;
            var cancel = dialog.GetVisualDescendants().OfType<Button>()
                .Single(button => Equals(button.Content, Language.settings_cancel));
            cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Assert.That(await result).IsFalse();
            await Assert.That(preferences.Hidden).IsEmpty();
            await Assert.That(preferences.ShowExplorerOnStart).IsTrue();
        }
        finally
        {
            owner.Close();
        }
    }
}
