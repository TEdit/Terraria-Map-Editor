using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using TEdit.Configuration;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit5.Editor;
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Inspect;
using TEdit5.ViewModels.Tools;
using TEdit5.ViewModels.WorldPanels;
using TEdit5.Views;

namespace TEdit5.Tests.ContentVersion;

// The shared picker filter tracks the active world for the entire process.
[CollectionDefinition(nameof(ContentVersionTests), DisableParallelization = true)]
public sealed class ContentVersionCollection;

[Collection(nameof(ContentVersionTests))]
public sealed partial class ContentVersionTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("tedit-content-version-");
    private string FileName(string name) => Path.Combine(_root.FullName, name);
    public void Dispose() => _root.Delete(recursive: true);

    private MainWindowViewModel Shell()
    {
        var preferences = new EditorPreferences { WorldViews = new WorldViewStateStore(FileName("views.json")) };
        var documents = new DocumentService(preferences, FileName("autosaves"), null);
        return new(documents, new ToolSelectionViewModel([new ArrowTool()]), preferences);
    }

    private static DocumentViewModel Install(MainWindowViewModel shell, bool modded = false, string? path = null)
    {
        var world = new World(80, 100, "Content tests")
        {
            Tiles = new Tile[100, 80], Version = 279, IsTModLoader = modded
        };
        var doc = new DocumentViewModel(world, shell.ToolSelection, shell.ToolSelection.TilePicker) { FilePath = path };
        shell.ReplaceDocument(doc);
        return doc;
    }

    [AvaloniaFact]
    public void CompactMenuKeepsContentVersionReachableAndDisablesManualChoiceWhileLocked()
    {
        using var shell = Shell();
        var window = new MainWindow { Width = 800, Height = 600, DataContext = shell };
        window.FindControl<ContentControl>("GameHost")!.ContentTemplate =
            new FuncDataTemplate<DocumentViewModel>((_, _) => new Border());
        try
        {
            window.Show();
            var menu = window.FindControl<Menu>("MainMenu")!;
            var version = window.FindControl<MenuItem>("ContentVersionMenu")!;
            var toggle = window.FindControl<MenuItem>("LockToWorldVersion")!;
            var choices = window.FindControl<ComboBox>("SpecificContentVersion")!;
            Assert.Same(version, menu.Items.Last());
            Assert.False(version.IsEnabled);
            Install(shell, modded: true);
            window.UpdateLayout();
            var help = Assert.IsType<MenuItem>(menu.Items[^2]);
            Assert.Equal(Language.menu_help, help.Header);
            Assert.True(help.Bounds.Right <= version.Bounds.Left);
            Assert.True(version.IsEnabled);
            Assert.True(version.Bounds.Width >= version.DesiredSize.Width - 1);
            Assert.True(version.Bounds.Width > 0);
            Assert.InRange(version.Bounds.Right, 1, menu.Bounds.Width);
            version.IsSubMenuOpen = true;
            Dispatcher.UIThread.RunJobs();
            Assert.True(toggle.IsChecked);
            Assert.False(choices.IsEffectivelyEnabled);
            toggle.IsChecked = false;
            Assert.True(choices.IsEffectivelyEnabled);
            choices.SelectedIndex = 3;
            Assert.Equal("1.3.5.3", shell.ContentVersionLabel);
            toggle.IsChecked = true;
            Assert.Equal("1.4.4.9", shell.ContentVersionLabel);
            toggle.IsChecked = false;
            Assert.Equal("1.3.5.3", choices.SelectedValue);
            version.IsSubMenuOpen = false;
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void LockUsesLoadedSaveVersionAndUnlockRestoresManualChoice()
    {
        using var shell = Shell();
        Assert.False(shell.CanSelectContentVersion);
        Assert.Equal(new[] { "Latest", "1.4.4.9", "1.4.3.6", "1.3.5.3", "1.2.4.1" },
            shell.ContentVersionOptions.Select(o => o.Key));
        var doc = Install(shell);
        Assert.True(shell.CanSelectContentVersion);
        Assert.Equal(Language.settings_content_version_latest, shell.ContentVersionLabel);
        shell.SpecificContentVersion = "1.3.5.3";
        Assert.False(ContentVersionFilter.IsTileAllowed(470));
        shell.LockToWorldVersion = true;
        Assert.False(shell.CanSelectContentVersion);
        Assert.Equal("1.4.4.9", shell.ContentVersionLabel);
        Assert.True(ContentVersionFilter.IsTileAllowed(470));
        Assert.False(ContentVersionFilter.IsTileAllowed(693));
        shell.SpecificContentVersion = "1.2.4.1";
        shell.LockToWorldVersion = false;
        Assert.Equal("1.3.5.3", shell.ContentVersionLabel);
        Assert.False(ContentVersionFilter.IsTileAllowed(470));
        Assert.Equal(279u, doc.World.Version);
        Assert.False(doc.IsModified);
        shell.SelectedDocument = null;
        Assert.False(ContentVersionFilter.IsActive);
    }

    [AvaloniaFact]
    public void SamePathConversionSaveRefreshesLockedLabelAndPickerLimitsWithoutReopening()
    {
        using var shell = Shell();
        var path = FileName("converted.wld");
        var doc = Install(shell, path: path);
        shell.LockToWorldVersion = true;
        Assert.Equal("1.4.4.9", shell.ContentVersionLabel);
        Assert.True(ContentVersionFilter.IsTileAllowed(470));
        var result = new WorldMatch("Stone", "Tile", 10, 20, null) { Choice = new(QueryCategory.Tiles, 1, "Stone") };
        doc.Inspection.Results = new([result], 1001);
        doc.Inspection.CurrentResult = result;
        doc.MarkSaved(path);
        Assert.Equal(1001, doc.Inspection.Results.Total);
        var labels = new List<string>();
        shell.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(shell.ContentVersionLabel)) labels.Add(shell.ContentVersionLabel);
        };
        // A conversion can adopt a new save format on the same World instance.
        doc.World.Version = WorldConfiguration.SaveConfiguration.GameVersionToSaveVersion["1.3.5.3"];
        doc.MarkSaved(path);
        Assert.Same(doc, shell.SelectedDocument);
        Assert.True(shell.LockToWorldVersion);
        Assert.Equal("1.3.5.3", shell.ContentVersionLabel);
        Assert.Contains("1.3.5.3", labels);
        Assert.False(ContentVersionFilter.IsTileAllowed(470));
        Assert.Equal(0, doc.Inspection.Results.Total);
        Assert.Null(doc.Inspection.CurrentResult);
    }

    [AvaloniaFact]
    public void FilterSettingsAreIndependentAndOnlyRefreshInheritedChoicesOnApply()
    {
        using var shell = Shell();
        Install(shell, modded: true);
        var draft = new SettingsViewModel(shell.Preferences, MainWindow.Languages());
        Assert.True(draft.FilterTModLoaderWorldContent);
        Assert.False(draft.FilterVanillaWorldContent);
        draft.FilterTModLoaderWorldContent = false;
        draft.FilterVanillaWorldContent = true;
        Assert.True(shell.LockToWorldVersion);
        Assert.True(draft.Apply(shell));
        Assert.False(shell.LockToWorldVersion);
        Install(shell);
        Assert.True(shell.LockToWorldVersion);
        shell.LockToWorldVersion = false;
        shell.SpecificContentVersion = "1.2.4.1";
        shell.RefreshContentVersion();
        Assert.False(shell.LockToWorldVersion);
        Assert.Equal("1.2.4.1", shell.ContentVersionLabel);
    }

    [AvaloniaFact]
    public void OverridesSurviveNewSessionAndNeverLeakBetweenWorldsWithIdenticalSaveVersions()
    {
        var first = FileName("north.wld");
        var second = FileName("south.wld");
        using (var shell = Shell())
        {
            var doc = Install(shell, modded: true, first);
            Assert.True(shell.LockToWorldVersion);
            shell.LockToWorldVersion = false;
            doc.WorldViews.SaveState(first, 11, 12, 3);
            shell.SpecificContentVersion = "1.3.5.3";
            doc.WorldViews.SaveState(first, 15, 16, 4);
            doc.WorldViews.Flush();
            Install(shell, modded: true, second);
            Assert.True(shell.LockToWorldVersion);
            Assert.Equal("Latest", shell.SpecificContentVersion);
            Install(shell);
            Assert.False(shell.LockToWorldVersion);
            Assert.False(ContentVersionFilter.IsActive);
        }
        using var reopened = Shell();
        var restored = Install(reopened, modded: true, first);
        Assert.Equal(4, restored.WorldViews.GetState(first)!.Zoom);
        Assert.False(reopened.LockToWorldVersion);
        Assert.Equal("1.3.5.3", reopened.ContentVersionLabel);
        Assert.False(ContentVersionFilter.IsTileAllowed(470));
        reopened.SpecificContentVersion = "Latest";
        reopened.LockToWorldVersion = true;
        var state = new WorldViewStateStore(FileName("views.json")).GetState(first)!;
        Assert.Null(state.ContentVersion);
        Assert.Equal(4, state.Zoom);
    }

    [Fact]
    public void SavedKeysRespectPlatformCaseAndIgnoreUnsavedDocuments()
    {
        var path = FileName("views.json");
        var store = new WorldViewStateStore(path);
        var choice = new ContentVersionPreference(false, "1.3.5.3");
        store.SaveContentVersion(null, choice);
        Assert.Null(store.GetContentVersion(null));
        store.SaveContentVersion(FileName("House.wld"), choice);
        var saved = new WorldViewStateStore(path);
        Assert.Equal(choice, saved.GetContentVersion(FileName("House.wld")));
        Assert.Equal(OperatingSystem.IsWindows() ? choice : null, saved.GetContentVersion(FileName("house.wld")));
    }

    [AvaloniaFact]
    public async Task FirstSaveAndSaveAsCarryTheChoiceWithoutDowngradingWorldData()
    {
        using var shell = Shell();
        var builder = new NewWorldViewModel();
        builder.Draft.TilesWide = 200;
        builder.Draft.TilesHigh = 450;
        builder.Draft.GroundLevel = 100;
        builder.Draft.RockLevel = 190;
        var world = await builder.CreateAsync(null, TestContext.Current.CancellationToken);
        world.Tiles[20, 20] = new Tile { Wall = 347 };
        var version = world.Version;
        shell.ReplaceDocument(new(world, shell.ToolSelection, shell.ToolSelection.TilePicker));
        shell.SpecificContentVersion = "1.4.4.9";
        Assert.False(ContentVersionFilter.IsWallAllowed(347));
        Assert.False(File.Exists(FileName("views.json")));
        var first = FileName("first.wld");
        var copy = FileName("copy.wld");
        await shell.SaveAsync(first);
        await shell.SaveAsync(copy);
        var stored = new WorldViewStateStore(FileName("views.json"));
        Assert.Equal("1.4.4.9", stored.GetContentVersion(first)?.SpecificVersion);
        Assert.Equal("1.4.4.9", stored.GetContentVersion(copy)?.SpecificVersion);
        shell.SpecificContentVersion = "Latest";
        await shell.OpenAsync(first);
        Assert.Equal("1.4.4.9", shell.ContentVersionLabel);
        Assert.Equal(version, shell.SelectedDocument!.World.Version);
        Assert.Equal(347, shell.SelectedDocument.World.Tiles[20, 20].Wall);
        await shell.OpenAsync(copy);
        Assert.False(ContentVersionFilter.IsActive);
    }
}
