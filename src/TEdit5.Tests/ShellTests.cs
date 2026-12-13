using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.VisualTree;
using System.Globalization;
using TEdit.Editor;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit.ViewModel;
using TEdit5.Editor;
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit5.ViewModels.WorldPanels;
using TEdit5.Views;

namespace TEdit5.Tests;

public class ShellTests
{
    private static MainWindowViewModel CreateModel()
    {
        var service = new DocumentService();
        return new(service, new ToolSelectionViewModel([new ArrowTool(), new SelectTool(), new PencilTool()]));
    }

    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments(800, 1)]
    [Arguments(800, 1.5)]
    [Arguments(1024, 1)]
    [Arguments(1280, 1)]
    [Arguments(1280, 1.25)]
    [Arguments(1440, 1)]
    [Arguments(1600, 1)]
    [Arguments(1600, 1.5)]
    public async Task TileHoverKeepsViewportSizeAndPositionStable(int width, double scale)
    {
        var model = CreateModel();
        var world = new World(450, 200, nameof(ShellTests)) { Tiles = new Tile[200, 450] };
        world.Tiles[1, 1] = new Tile
        {
            IsActive = true, Type = 21, Wall = 10, U = 1008, V = 144,
            TileColor = 3, WallColor = 6, Actuator = true, InActive = true, LiquidAmount = 255,
            WireRed = true, WireGreen = true, WireBlue = true, WireYellow = true
        };
        var doc = new DocumentViewModel(world, model.ToolSelection, model.ToolSelection.TilePicker);
        model.ReplaceDocument(doc);
        var window = new MainWindow { DataContext = model, Width = width, Height = 800 };
        var host = window.FindControl<ContentControl>("GameHost")!;
        host.ContentTemplate = new FuncDataTemplate<DocumentViewModel>((_, _) => new Border());
        try
        {
            window.Show();
            window.SetRenderScaling(scale);
            doc.CursorTileCoordinate = new(0, 0);
            window.UpdateLayout();
            var before = host.Bounds;
            var origin = Avalonia.VisualExtensions.TranslatePoint(host, default, window);
            var extras = window.FindControl<TextBox>("ExtrasText")!;
            var previousText = extras.Text;
            doc.CursorTileCoordinate = new(1, 1);
            window.UpdateLayout();
            await Assert.That(extras.Text).IsNotEqualTo(previousText);
            await Assert.That(host.Bounds).IsEqualTo(before);
            await Assert.That(Avalonia.VisualExtensions.TranslatePoint(host, default, window)).IsEqualTo(origin);
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task WindowShowsAllAvailablePanelsAndPreservesViewportInjection()
    {
        var model = CreateModel();
        var window = new MainWindow { DataContext = model, Width = 1280, Height = 720 };
        var host = window.FindControl<ContentControl>("GameHost")!;
        var viewport = new Border();
        host.ContentTemplate = new FuncDataTemplate<DocumentViewModel>((_, _) => viewport);
        try
        {
            window.Show();
            await Assert.That(model.HasWorld).IsFalse();
            await Assert.That(host.IsVisible).IsFalse();
            await Assert.That(model.Sidebar.Available(SidebarTab.PlayerEditor)).IsFalse();
            model.Preferences.EnablePlayerEditor = true;
            model.Sidebar.Open(SidebarTab.Scripting);
            window.UpdateLayout();
            var scripts = window.GetVisualDescendants().OfType<Views.Scripting.ScriptingPanel>().Single();
            model.Sidebar.Open(SidebarTab.WorldProperties);
            var world = new World(450, 200, nameof(ShellTests)) { Tiles = new Tile[200, 450] };
            var changes = new List<string?>();
            world.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
            var doc = new DocumentViewModel(world, model.ToolSelection, model.ToolSelection.TilePicker);
            model.DocumentService.Documents.Add(doc);
            model.SelectedDocument = doc;
            window.UpdateLayout();
            await Assert.That(host.IsVisible).IsTrue();
            await Assert.That(host.Content).IsSameReferenceAs(doc);
            await Assert.That(viewport.Bounds.Width > 300).IsTrue();
            model.ToolSelection.SelectTool("Pencil");
            model.Sidebar.Open(SidebarTab.Palette);
            window.UpdateLayout();
            model.Sidebar.Open(SidebarTab.WorldProperties);
            window.UpdateLayout();
            var normal = host.Bounds.Width;
            model.Sidebar.Click(SidebarTab.WorldProperties);
            window.UpdateLayout();
            await Assert.That(model.Sidebar.IsCollapsed).IsTrue();
            await Assert.That(host.Bounds.Width > normal).IsTrue();
            model.Sidebar.TogglePicker();
            window.UpdateLayout();
            await Assert.That(model.Sidebar.IsCollapsed).IsFalse();
            await Assert.That(model.Sidebar.Picking).IsTrue();
            foreach (var panel in model.Sidebar.Shortcuts)
            {
                model.Sidebar.Open(panel.Id);
                window.UpdateLayout();
                await Assert.That(host.Bounds.Width).IsEqualTo(normal);
                await Assert.That(model.Sidebar.Picking).IsFalse();
                await Assert.That(doc.IsModified).IsFalse().Because(panel.Id + " " + string.Join(", ", changes));
                await Assert.That(host.Content).IsSameReferenceAs(doc);
            }
            await Assert.That(doc.IsModified).IsFalse();
            model.Sidebar.Open(SidebarTab.Scripting);
            window.UpdateLayout();
            await Assert.That(window.GetVisualDescendants().OfType<Views.Scripting.ScriptingPanel>().Single()).IsSameReferenceAs(scripts);
            await Assert.That(window.GetVisualDescendants().OfType<ActivityBar>().Single().Bounds.Height > 200).IsTrue();
        }
        finally
        {
            model.SelectedDocument?.MarkSaved("test.wld");
            window.Close();
        }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task FrameChangesStageRestoreAndCommitAsOneUndoableEdit()
    {
        using var model = CreateModel();
        var world = new World(450, 200, nameof(ShellTests))
        {
            Tiles = new Tile[200, 450], Version = WorldConfiguration.CompatibleVersion
        };
        var doc = new DocumentViewModel(world, model.ToolSelection, model.ToolSelection.TilePicker);
        model.ReplaceDocument(doc);
        world.Tiles[3, 4] = new Tile { IsActive = true, Type = 4, U = 18, V = 36 };
        doc.Selection.SetRectangle(new(3, 4), new(5, 5));
        var edit = new FrameEdit(doc);
        int row = edit.GetRows().ShouldHaveSingleItem();
        edit.Move(18, -18);
        await Assert.That(edit.Preview(row)).IsEqualTo(((short)36, (short)18));
        await Assert.That(world.Tiles[3, 4].U).IsEqualTo(18);
        edit.Restore();
        edit.Apply();
        await Assert.That(doc.UndoManager.History).IsEmpty();
        edit.Set(20, 40);
        edit.Move(-2, 14);
        (int, int, int, int) region = default;
        doc.TilesChanged += (x, y, h, w) => region = (x, y, h, w);
        edit.Apply();
        await Assert.That(region).IsEqualTo((3, 4, 2, 3));
        await Assert.That(world.Tiles[3, 4].V).IsEqualTo(54);
        await Assert.That(world.Tiles[5, 5].U).IsEqualTo(18);
        await Assert.That(world.Tiles[6, 5].U).IsEqualTo(0);
        await Assert.That(doc.UndoManager.History).HasSingleItem();
        await Assert.That(doc.IsModified).IsTrue();
        doc.NavigateHistory(0);
        await Assert.That(world.Tiles[3, 4].V).IsEqualTo(36);
        await Assert.That(doc.IsModified).IsFalse();
    }

    [Test]
    public async Task AllDesktopLanguagesResolveWpfResourceSets()
    {
        string[] contentVersionKeys =
        [
            nameof(Language.settings_content_version), nameof(Language.settings_content_version_desc),
            nameof(Language.settings_content_version_latest), nameof(Language.settings_content_version_world),
            nameof(Language.settings_content_version_specific), nameof(Language.settings_filter_vanilla_world),
            nameof(Language.settings_filter_tmodloader_world), nameof(Language.settings_filter_world_desc)
        ];
        foreach (var (locale, name) in MainWindow.Languages())
        {
            var resources = Language.ResourceManager.GetResourceSet(CultureInfo.GetCultureInfo(locale), true, false);
            await Assert.That(resources).IsNotNull();
            await Assert.That(string.IsNullOrWhiteSpace(name)).IsFalse();
            await Assert.That(string.IsNullOrWhiteSpace(resources.GetString(nameof(Language.menu_file_open)))).IsFalse().Because(locale);
            foreach (var key in contentVersionKeys)
                await Assert.That(string.IsNullOrWhiteSpace(resources.GetString(key))).IsFalse().Because($"{locale} {key}");
        }
        foreach (var panel in SidebarDefinition.DefaultOrder)
        {
            await Assert.That(Language.ResourceManager.GetString(panel.NameKey)).IsNotNull();
            await Assert.That(Language.ResourceManager.GetString(panel.GroupKey)).IsNotNull();
        }
    }

    [Test]
    public async Task DisplayOrderIsIndependentFromPanelIdsAndAvailability()
    {
        var preferences = new EditorPreferences { PanelOrder = [SidebarTab.History, SidebarTab.History, (SidebarTab)999] };
        var sidebar = new SidebarViewModel(preferences);
        await Assert.That(sidebar.Panels.Count()).IsEqualTo(Enum.GetValues<SidebarTab>().Length);
        await Assert.That(sidebar.Shortcuts.First().Id).IsEqualTo(SidebarTab.History);
        sidebar.Move(SidebarTab.Clipboard, 0);
        sidebar.Show(SidebarTab.Clipboard, false);
        await Assert.That(sidebar.Shortcuts.First().Id).IsEqualTo(SidebarTab.Clipboard);
        sidebar.Show(SidebarTab.Find, false);
        await Assert.That(sidebar.Shortcuts).DoesNotContain(d => d.Id == SidebarTab.Find);
        sidebar.Open(SidebarTab.Find);
        sidebar.Open(SidebarTab.NbtExplorer);
        await Assert.That(sidebar.Selected).IsEqualTo(SidebarTab.Find);
        sidebar.Reset();
        await Assert.That(sidebar.Panels.First().Id).IsEqualTo(SidebarTab.WorldProperties);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task OpenPaintUndoRedoSaveCopyAndReopen()
    {
        using var model = CreateModel();
        var builder = new NewWorldViewModel();
        builder.Draft.TilesWide = 200;
        builder.Draft.TilesHigh = 450;
        builder.Draft.GroundLevel = 100;
        builder.Draft.RockLevel = 190;
        var world = await builder.CreateAsync(null, CancellationToken.None);
        var tools = model.ToolSelection;
        model.ReplaceDocument(new DocumentViewModel(world, tools, tools.TilePicker));
        var folder = Directory.CreateTempSubdirectory(nameof(OpenPaintUndoRedoSaveCopyAndReopen));
        string source = Path.Combine(folder.FullName, "source.wld");
        string copy = Path.Combine(folder.FullName, "copy.wld");
        try
        {
            await model.SaveAsync(source);
            await model.OpenAsync(source);
            var doc = model.SelectedDocument!;
            var original = doc.World.Tiles[50, 40];
            tools.SelectTool("Pencil");
            tools.TilePicker.TileStyleActive = true;
            tools.TilePicker.WallStyleActive = false;
            tools.TilePicker.Tile = original.Type == 1 ? 2 : 1;
            var pencil = tools.ActiveTool.ShouldBeOfType<PencilTool>();
            pencil.Start(doc.WorldEditor, new(50, 40), true, false);
            pencil.Finish();
            await Assert.That(doc.World.Tiles[50, 40].IsActive).IsTrue();
            await Assert.That(doc.World.Tiles[50, 40].Type).IsEqualTo(tools.TilePicker.Tile);
            await Assert.That(doc.UndoManager.History).HasSingleItem();
            doc.NavigateHistory(0);
            await Assert.That(doc.World.Tiles[50, 40].IsActive).IsEqualTo(original.IsActive);
            await Assert.That(doc.World.Tiles[50, 40].Type).IsEqualTo(original.Type);
            await Assert.That(doc.IsModified).IsFalse();
            doc.NavigateHistory(1);
            await Assert.That(doc.IsModified).IsTrue();
            await model.SaveAsync(copy);
            await model.OpenAsync(copy);
            var edited = model.SelectedDocument!.World.Tiles[50, 40];
            await Assert.That(edited.IsActive).IsTrue();
            await Assert.That(edited.Type).IsEqualTo(tools.TilePicker.Tile);
            await Assert.That(model.SelectedDocument.IsModified).IsFalse();
            await model.OpenAsync(source);
            var unchanged = model.SelectedDocument!.World.Tiles[50, 40];
            await Assert.That(unchanged.IsActive).IsEqualTo(original.IsActive);
            await Assert.That(unchanged.Type).IsEqualTo(original.Type);
        }
        finally { folder.Delete(recursive: true); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task SaveReopenAndFailedOpenKeepSessionAndDirtyStateConsistent()
    {
        using var model = CreateModel();
        var builder = new NewWorldViewModel();
        builder.Draft.TilesWide = 200;
        builder.Draft.TilesHigh = 450;
        builder.Draft.GroundLevel = 100;
        builder.Draft.RockLevel = 190;
        var world = await builder.CreateAsync(null, CancellationToken.None);
        var doc = new DocumentViewModel(world, model.ToolSelection, model.ToolSelection.TilePicker);
        model.ReplaceDocument(doc);
        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.wld");
        try
        {
            using (var op = doc.TryBeginOperation(Language.progress_saving_world))
            {
                await Assert.That(model.IsIdle).IsFalse();
                await Assert.That(model.CanEdit).IsFalse();
                await Assert.That(doc.TryBeginOperation(Language.progress_saving_world)).IsNull();
            }
            await Assert.That(model.CanEdit).IsTrue();
            world.Title = nameof(ShellTests);
            await Assert.That(doc.IsModified).IsTrue();
            await model.SaveAsync(path);
            await Assert.That(doc.IsModified).IsFalse();
            world.Title += "2";
            await model.SaveAsync(path);
            await Assert.That(File.Exists(path + ".TEdit")).IsTrue();
            await model.OpenAsync(path);
            await Assert.That(model.SelectedDocument).IsNotSameReferenceAs(doc);
            await Assert.That(model.SelectedDocument!.World.Title).IsEqualTo(world.Title);
            await Assert.That(model.SelectedDocument.IsModified).IsFalse();
            var current = model.SelectedDocument;
            current.MarkModified();
            await Assert.That(() => model.OpenAsync(path + ".missing")).Throws<Exception>();
            await Assert.That(model.SelectedDocument).IsSameReferenceAs(current);
            await Assert.That(current.IsModified).IsTrue();
            await Assert.That(model.CanEdit).IsTrue();
            await Assert.That(model.DocumentService.Documents).HasSingleItem();
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".TEdit");
            File.Delete(path + ".tmp");
        }
    }
}
