using TEdit.Editor.Search;
using TUnit.Assertions.Enums;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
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
[NotInParallel]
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

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task CompactMenuKeepsContentVersionReachableAndDisablesManualChoiceWhileLocked()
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
            await Assert.That(menu.Items.Last()).IsSameReferenceAs(version);
            await Assert.That(version.IsEnabled).IsFalse();
            Install(shell, modded: true);
            window.UpdateLayout();
            var help = menu.Items[^2].ShouldBeOfType<MenuItem>();
            await Assert.That(help.Header).IsEqualTo(Language.menu_help);
            await Assert.That(help.Bounds.Right <= version.Bounds.Left).IsTrue();
            await Assert.That(version.IsEnabled).IsTrue();
            await Assert.That(version.Bounds.Width >= version.DesiredSize.Width - 1).IsTrue();
            await Assert.That(version.Bounds.Width > 0).IsTrue();
            await Assert.That(version.Bounds.Right).IsBetween(1, menu.Bounds.Width);
            version.IsSubMenuOpen = true;
            Dispatcher.UIThread.RunJobs();
            await Assert.That(toggle.IsChecked).IsTrue();
            await Assert.That(choices.IsEffectivelyEnabled).IsFalse();
            toggle.IsChecked = false;
            await Assert.That(choices.IsEffectivelyEnabled).IsTrue();
            choices.SelectedIndex = 3;
            await Assert.That(shell.ContentVersionLabel).IsEqualTo("1.3.5.3");
            toggle.IsChecked = true;
            await Assert.That(shell.ContentVersionLabel).IsEqualTo("1.4.4.9");
            toggle.IsChecked = false;
            await Assert.That(choices.SelectedValue).IsEqualTo("1.3.5.3");
            version.IsSubMenuOpen = false;
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task LockUsesLoadedSaveVersionAndUnlockRestoresManualChoice()
    {
        using var shell = Shell();
        await Assert.That(shell.CanSelectContentVersion).IsFalse();
        await Assert.That(shell.ContentVersionOptions.Select(o => o.Key)).IsEquivalentTo(new[] { "Latest", "1.4.4.9", "1.4.3.6", "1.3.5.3", "1.2.4.1" }, CollectionOrdering.Matching);
        var doc = Install(shell);
        await Assert.That(shell.CanSelectContentVersion).IsTrue();
        await Assert.That(shell.ContentVersionLabel).IsEqualTo(Language.settings_content_version_latest);
        shell.SpecificContentVersion = "1.3.5.3";
        await Assert.That(ContentVersionFilter.IsTileAllowed(470)).IsFalse();
        shell.LockToWorldVersion = true;
        await Assert.That(shell.CanSelectContentVersion).IsFalse();
        await Assert.That(shell.ContentVersionLabel).IsEqualTo("1.4.4.9");
        await Assert.That(ContentVersionFilter.IsTileAllowed(470)).IsTrue();
        await Assert.That(ContentVersionFilter.IsTileAllowed(693)).IsFalse();
        shell.SpecificContentVersion = "1.2.4.1";
        shell.LockToWorldVersion = false;
        await Assert.That(shell.ContentVersionLabel).IsEqualTo("1.3.5.3");
        await Assert.That(ContentVersionFilter.IsTileAllowed(470)).IsFalse();
        await Assert.That(doc.World.Version).IsEqualTo(279u);
        await Assert.That(doc.IsModified).IsFalse();
        shell.SelectedDocument = null;
        await Assert.That(ContentVersionFilter.IsActive).IsFalse();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task SamePathConversionSaveRefreshesLockedLabelAndPickerLimitsWithoutReopening()
    {
        using var shell = Shell();
        var path = FileName("converted.wld");
        var doc = Install(shell, path: path);
        shell.LockToWorldVersion = true;
        await Assert.That(shell.ContentVersionLabel).IsEqualTo("1.4.4.9");
        await Assert.That(ContentVersionFilter.IsTileAllowed(470)).IsTrue();
        var result = new WorldMatch("Stone", "Tile", 10, 20, null) { Choice = new(QueryCategory.Tiles, 1, "Stone") };
        doc.Inspection.Results = new([result], 1001);
        doc.Inspection.CurrentResult = result;
        doc.MarkSaved(path);
        await Assert.That(doc.Inspection.Results.Total).IsEqualTo(1001);
        var labels = new List<string>();
        shell.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(shell.ContentVersionLabel)) labels.Add(shell.ContentVersionLabel);
        };
        // A conversion can adopt a new save format on the same World instance.
        doc.World.Version = WorldConfiguration.SaveConfiguration.GameVersionToSaveVersion["1.3.5.3"];
        doc.MarkSaved(path);
        await Assert.That(shell.SelectedDocument).IsSameReferenceAs(doc);
        await Assert.That(shell.LockToWorldVersion).IsTrue();
        await Assert.That(shell.ContentVersionLabel).IsEqualTo("1.3.5.3");
        await Assert.That(labels).Contains("1.3.5.3");
        await Assert.That(ContentVersionFilter.IsTileAllowed(470)).IsFalse();
        await Assert.That(doc.Inspection.Results.Total).IsEqualTo(0);
        await Assert.That(doc.Inspection.CurrentResult).IsNull();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task FilterSettingsAreIndependentAndOnlyRefreshInheritedChoicesOnApply()
    {
        using var shell = Shell();
        Install(shell, modded: true);
        var draft = new SettingsViewModel(shell.Preferences, MainWindow.Languages());
        await Assert.That(draft.FilterTModLoaderWorldContent).IsTrue();
        await Assert.That(draft.FilterVanillaWorldContent).IsFalse();
        draft.FilterTModLoaderWorldContent = false;
        draft.FilterVanillaWorldContent = true;
        await Assert.That(shell.LockToWorldVersion).IsTrue();
        await Assert.That(draft.Apply(shell)).IsTrue();
        await Assert.That(shell.LockToWorldVersion).IsFalse();
        Install(shell);
        await Assert.That(shell.LockToWorldVersion).IsTrue();
        shell.LockToWorldVersion = false;
        shell.SpecificContentVersion = "1.2.4.1";
        shell.RefreshContentVersion();
        await Assert.That(shell.LockToWorldVersion).IsFalse();
        await Assert.That(shell.ContentVersionLabel).IsEqualTo("1.2.4.1");
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task OverridesSurviveNewSessionAndNeverLeakBetweenWorldsWithIdenticalSaveVersions()
    {
        var first = FileName("north.wld");
        var second = FileName("south.wld");
        using (var shell = Shell())
        {
            var doc = Install(shell, modded: true, first);
            await Assert.That(shell.LockToWorldVersion).IsTrue();
            shell.LockToWorldVersion = false;
            doc.WorldViews.SaveState(first, 11, 12, 3);
            shell.SpecificContentVersion = "1.3.5.3";
            doc.WorldViews.SaveState(first, 15, 16, 4);
            doc.WorldViews.Flush();
            Install(shell, modded: true, second);
            await Assert.That(shell.LockToWorldVersion).IsTrue();
            await Assert.That(shell.SpecificContentVersion).IsEqualTo("Latest");
            Install(shell);
            await Assert.That(shell.LockToWorldVersion).IsFalse();
            await Assert.That(ContentVersionFilter.IsActive).IsFalse();
        }
        using var reopened = Shell();
        var restored = Install(reopened, modded: true, first);
        await Assert.That(restored.WorldViews.GetState(first)!.Zoom).IsEqualTo(4);
        await Assert.That(reopened.LockToWorldVersion).IsFalse();
        await Assert.That(reopened.ContentVersionLabel).IsEqualTo("1.3.5.3");
        await Assert.That(ContentVersionFilter.IsTileAllowed(470)).IsFalse();
        reopened.SpecificContentVersion = "Latest";
        reopened.LockToWorldVersion = true;
        var state = new WorldViewStateStore(FileName("views.json")).GetState(first)!;
        await Assert.That(state.ContentVersion).IsNull();
        await Assert.That(state.Zoom).IsEqualTo(4);
    }

    [Test]
    public async Task SavedKeysRespectPlatformCaseAndIgnoreUnsavedDocuments()
    {
        var path = FileName("views.json");
        var store = new WorldViewStateStore(path);
        var choice = new ContentVersionPreference(false, "1.3.5.3");
        store.SaveContentVersion(null, choice);
        await Assert.That(store.GetContentVersion(null)).IsNull();
        store.SaveContentVersion(FileName("House.wld"), choice);
        var saved = new WorldViewStateStore(path);
        await Assert.That(saved.GetContentVersion(FileName("House.wld"))).IsEqualTo(choice);
        await Assert.That(saved.GetContentVersion(FileName("house.wld"))).IsEqualTo(OperatingSystem.IsWindows() ? choice : null);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task FirstSaveAndSaveAsCarryTheChoiceWithoutDowngradingWorldData()
    {
        using var shell = Shell();
        var builder = new NewWorldViewModel();
        builder.Draft.TilesWide = 200;
        builder.Draft.TilesHigh = 450;
        builder.Draft.GroundLevel = 100;
        builder.Draft.RockLevel = 190;
        var world = await builder.CreateAsync(null, TestContext.Current!.Execution.CancellationToken);
        world.Tiles[20, 20] = new Tile { Wall = 347 };
        var version = world.Version;
        shell.ReplaceDocument(new(world, shell.ToolSelection, shell.ToolSelection.TilePicker));
        shell.SpecificContentVersion = "1.4.4.9";
        await Assert.That(ContentVersionFilter.IsWallAllowed(347)).IsFalse();
        await Assert.That(File.Exists(FileName("views.json"))).IsFalse();
        var first = FileName("first.wld");
        var copy = FileName("copy.wld");
        await shell.SaveAsync(first);
        await shell.SaveAsync(copy);
        var stored = new WorldViewStateStore(FileName("views.json"));
        await Assert.That(stored.GetContentVersion(first)?.SpecificVersion).IsEqualTo("1.4.4.9");
        await Assert.That(stored.GetContentVersion(copy)?.SpecificVersion).IsEqualTo("1.4.4.9");
        shell.SpecificContentVersion = "Latest";
        await shell.OpenAsync(first);
        await Assert.That(shell.ContentVersionLabel).IsEqualTo("1.4.4.9");
        await Assert.That(shell.SelectedDocument!.World.Version).IsEqualTo(version);
        await Assert.That(shell.SelectedDocument.World.Tiles[20, 20].Wall).IsEqualTo(347);
        await shell.OpenAsync(copy);
        await Assert.That(ContentVersionFilter.IsActive).IsFalse();
    }
}
