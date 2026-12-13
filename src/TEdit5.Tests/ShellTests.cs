using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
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

    [AvaloniaTheory]
    [InlineData(800, 1)]
    [InlineData(800, 1.5)]
    [InlineData(1024, 1)]
    [InlineData(1280, 1)]
    [InlineData(1280, 1.25)]
    [InlineData(1440, 1)]
    [InlineData(1600, 1)]
    [InlineData(1600, 1.5)]
    public void TileHoverKeepsViewportSizeAndPositionStable(int width, double scale)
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
            Assert.NotEqual(previousText, extras.Text);
            Assert.Equal(before, host.Bounds);
            Assert.Equal(origin, Avalonia.VisualExtensions.TranslatePoint(host, default, window));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void WindowShowsAllAvailablePanelsAndPreservesViewportInjection()
    {
        var model = CreateModel();
        var window = new MainWindow { DataContext = model, Width = 1280, Height = 720 };
        var host = window.FindControl<ContentControl>("GameHost")!;
        var viewport = new Border();
        host.ContentTemplate = new FuncDataTemplate<DocumentViewModel>((_, _) => viewport);
        try
        {
            window.Show();
            Assert.False(model.HasWorld);
            Assert.False(host.IsVisible);
            Assert.False(model.Sidebar.Available(SidebarTab.PlayerEditor));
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
            Assert.True(host.IsVisible);
            Assert.Same(doc, host.Content);
            Assert.True(viewport.Bounds.Width > 300);
            model.ToolSelection.SelectTool("Pencil");
            model.Sidebar.Open(SidebarTab.Palette);
            window.UpdateLayout();
            model.Sidebar.Open(SidebarTab.WorldProperties);
            window.UpdateLayout();
            var normal = host.Bounds.Width;
            model.Sidebar.Click(SidebarTab.WorldProperties);
            window.UpdateLayout();
            Assert.True(model.Sidebar.IsCollapsed);
            Assert.True(host.Bounds.Width > normal);
            model.Sidebar.TogglePicker();
            window.UpdateLayout();
            Assert.False(model.Sidebar.IsCollapsed);
            Assert.True(model.Sidebar.Picking);
            foreach (var panel in model.Sidebar.Shortcuts)
            {
                model.Sidebar.Open(panel.Id);
                window.UpdateLayout();
                Assert.Equal(normal, host.Bounds.Width);
                Assert.False(model.Sidebar.Picking);
                Assert.False(doc.IsModified, panel.Id + " " + string.Join(", ", changes));
                Assert.Same(doc, host.Content);
            }
            Assert.False(doc.IsModified);
            model.Sidebar.Open(SidebarTab.Scripting);
            window.UpdateLayout();
            Assert.Same(scripts, window.GetVisualDescendants().OfType<Views.Scripting.ScriptingPanel>().Single());
            Assert.True(window.GetVisualDescendants().OfType<ActivityBar>().Single().Bounds.Height > 200);
        }
        finally
        {
            model.SelectedDocument?.MarkSaved("test.wld");
            window.Close();
        }
    }

    [AvaloniaFact]
    public void FrameChangesStageRestoreAndCommitAsOneUndoableEdit()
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
        int row = Assert.Single(edit.GetRows());
        edit.Move(18, -18);
        Assert.Equal(((short)36, (short)18), edit.Preview(row));
        Assert.Equal(18, world.Tiles[3, 4].U);
        edit.Restore();
        edit.Apply();
        Assert.Empty(doc.UndoManager.History);
        edit.Set(20, 40);
        edit.Move(-2, 14);
        (int, int, int, int) region = default;
        doc.TilesChanged += (x, y, h, w) => region = (x, y, h, w);
        edit.Apply();
        Assert.Equal((3, 4, 2, 3), region);
        Assert.Equal(54, world.Tiles[3, 4].V);
        Assert.Equal(18, world.Tiles[5, 5].U);
        Assert.Equal(0, world.Tiles[6, 5].U);
        Assert.Single(doc.UndoManager.History);
        Assert.True(doc.IsModified);
        doc.NavigateHistory(0);
        Assert.Equal(36, world.Tiles[3, 4].V);
        Assert.False(doc.IsModified);
    }

    [Fact]
    public void AllDesktopLanguagesResolveWpfResourceSets()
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
            Assert.NotNull(resources);
            Assert.False(string.IsNullOrWhiteSpace(name));
            Assert.False(string.IsNullOrWhiteSpace(resources.GetString(nameof(Language.menu_file_open))), locale);
            foreach (var key in contentVersionKeys)
                Assert.False(string.IsNullOrWhiteSpace(resources.GetString(key)), $"{locale} {key}");
        }
        foreach (var panel in SidebarDefinition.DefaultOrder)
        {
            Assert.NotNull(Language.ResourceManager.GetString(panel.NameKey));
            Assert.NotNull(Language.ResourceManager.GetString(panel.GroupKey));
        }
    }

    [Fact]
    public void DisplayOrderIsIndependentFromPanelIdsAndAvailability()
    {
        var preferences = new EditorPreferences { PanelOrder = [SidebarTab.History, SidebarTab.History, (SidebarTab)999] };
        var sidebar = new SidebarViewModel(preferences);
        Assert.Equal(Enum.GetValues<SidebarTab>().Length, sidebar.Panels.Count());
        Assert.Equal(SidebarTab.History, sidebar.Shortcuts.First().Id);
        sidebar.Move(SidebarTab.Clipboard, 0);
        sidebar.Show(SidebarTab.Clipboard, false);
        Assert.Equal(SidebarTab.Clipboard, sidebar.Shortcuts.First().Id);
        sidebar.Show(SidebarTab.Find, false);
        Assert.DoesNotContain(sidebar.Shortcuts, d => d.Id == SidebarTab.Find);
        sidebar.Open(SidebarTab.Find);
        sidebar.Open(SidebarTab.NbtExplorer);
        Assert.Equal(SidebarTab.Find, sidebar.Selected);
        sidebar.Reset();
        Assert.Equal(SidebarTab.WorldProperties, sidebar.Panels.First().Id);
    }

    [AvaloniaFact]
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
            var pencil = Assert.IsType<PencilTool>(tools.ActiveTool);
            pencil.Start(doc.WorldEditor, new(50, 40), true, false);
            pencil.Finish();
            Assert.True(doc.World.Tiles[50, 40].IsActive);
            Assert.Equal(tools.TilePicker.Tile, doc.World.Tiles[50, 40].Type);
            Assert.Single(doc.UndoManager.History);
            doc.NavigateHistory(0);
            Assert.Equal(original.IsActive, doc.World.Tiles[50, 40].IsActive);
            Assert.Equal(original.Type, doc.World.Tiles[50, 40].Type);
            Assert.False(doc.IsModified);
            doc.NavigateHistory(1);
            Assert.True(doc.IsModified);
            await model.SaveAsync(copy);
            await model.OpenAsync(copy);
            var edited = model.SelectedDocument!.World.Tiles[50, 40];
            Assert.True(edited.IsActive);
            Assert.Equal(tools.TilePicker.Tile, edited.Type);
            Assert.False(model.SelectedDocument.IsModified);
            await model.OpenAsync(source);
            var unchanged = model.SelectedDocument!.World.Tiles[50, 40];
            Assert.Equal(original.IsActive, unchanged.IsActive);
            Assert.Equal(original.Type, unchanged.Type);
        }
        finally { folder.Delete(recursive: true); }
    }

    [AvaloniaFact]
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
                Assert.False(model.IsIdle);
                Assert.False(model.CanEdit);
                Assert.Null(doc.TryBeginOperation(Language.progress_saving_world));
            }
            Assert.True(model.CanEdit);
            world.Title = nameof(ShellTests);
            Assert.True(doc.IsModified);
            await model.SaveAsync(path);
            Assert.False(doc.IsModified);
            world.Title += "2";
            await model.SaveAsync(path);
            Assert.True(File.Exists(path + ".TEdit"));
            await model.OpenAsync(path);
            Assert.NotSame(doc, model.SelectedDocument);
            Assert.Equal(world.Title, model.SelectedDocument!.World.Title);
            Assert.False(model.SelectedDocument.IsModified);
            var current = model.SelectedDocument;
            current.MarkModified();
            await Assert.ThrowsAnyAsync<Exception>(() => model.OpenAsync(path + ".missing"));
            Assert.Same(current, model.SelectedDocument);
            Assert.True(current.IsModified);
            Assert.True(model.CanEdit);
            Assert.Single(model.DocumentService.Documents);
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".TEdit");
            File.Delete(path + ".tmp");
        }
    }
}
