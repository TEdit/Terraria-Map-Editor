using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using TEdit.Geometry;
using TEdit.Terraria;
using TEdit.Terraria.Objects;
using TEdit.Terraria.TModLoader;
using TEdit5.Services;
using TEdit5.ViewModels.Inspect;
using TEdit5.Views;
using TEdit5.Views.Inspect;

namespace TEdit5.Tests.Inspect;

public class SpriteOverrideTests
{
    private static TileProperty Tile(int id, string name) => new()
    {
        Id = id, Name = name, IsFramed = true, FrameSize = [new(2, 2)],
        Frames = [new() { Name = "Original", UV = new(0, 0), Size = new(2, 2), Id = 4 }]
    };

    [Test]
    [Arguments(21, "Container", "Vanilla", "Container")]
    [Arguments(30001, "CoralMod:Cabinet", "CoralMod", "Cabinet")]
    public async Task PublishedSheetIsLocalAndSurvivesReopenUntilReset(int id, string name, string mod, string key)
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var source = Tile(id, name);
            var other = Tile(22, "Other");
            var store = new ModTileConfigStore(dir.FullName);
            store.SaveTile(mod, "Neighbor", new ModTileOverride { FrameGap = new(5, 6) });
            var browser = new SpriteBrowserViewModel([source, other], dir.FullName);
            var unchanged = browser.AllSheets[1];
            var sheets = browser.AllSheets;
            browser.SelectedSheet = sheets[0];
            var editor = browser.Edit(browser.SelectedTile!, 0);
            editor.FrameGapX = 3;
            editor.SelectedFrame!.Name = "Edited";
            editor.CoordinateHeightsText = "16, 18";
            editor.SelectedFrame.UvX = 38;
            await Assert.That(sheets[0].Default.Name).IsEqualTo("Original");
            editor.Save();
            await Assert.That(sheets[0].Default.Name).IsEqualTo("Edited");
            await Assert.That(browser.SelectedStyle!.SizePixelsInterval).IsEqualTo(new Vector2Short(19, 18));
            await Assert.That(sheets[1]).IsSameReferenceAs(unchanged);
            await Assert.That(source.Frames![0].Name).IsEqualTo("Original");
            await Assert.That(source.FrameGap.X).IsEqualTo(2);
            store.ClearCache();
            await Assert.That(store.GetTileOverride(mod, key)!.Frames!.Single().Id).IsEqualTo(4);
            var reopened = new SpriteBrowserViewModel([source], dir.FullName);
            reopened.SelectedSheet = reopened.Sheets.Single();
            var opened = reopened.Edit(reopened.SelectedTile!, 0);
            await Assert.That(opened.CoordinateHeightsText).IsEqualTo("16, 18");
            await Assert.That(opened.SelectedFrame!.Name).IsEqualTo("Edited");
            await Assert.That(reopened.SelectedStyle!.UV.X).IsEqualTo(38);
            opened.Reset();
            await Assert.That(reopened.AllSheets[0].Default.Name).IsEqualTo("Original");
            store.ClearCache();
            await Assert.That(store.GetTileOverride(mod, key)).IsNull();
            await Assert.That(store.GetTileOverride(mod, "Neighbor")!.FrameGap).IsEqualTo(new Vector2Short(5, 6));
        }
        finally { dir.Delete(recursive: true); }
    }

    [Test]
    public async Task BadArchiveNameAndBrokenFileCannotReplaceWorkingSheet()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var bad = Tile(30001, "../Other:Cabinet");
            var good = Tile(30002, "CoralMod:Cabinet");
            var path = new ModTileConfigStore(dir.FullName).GetUserFilePath("CoralMod");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "{");
            var browser = new SpriteBrowserViewModel([bad, good], dir.FullName);
            await Assert.That(() => browser.Edit(bad, 0).Save()).ThrowsExactly<InvalidDataException>();
            await Assert.That(() => browser.Edit(good, 0).Save()).Throws<System.Text.Json.JsonException>();
            await Assert.That(File.ReadAllText(path)).IsEqualTo("{");
            foreach (var s in browser.Sheets) s.Default.Name.ShouldBe("Original");
        }
        finally { dir.Delete(recursive: true); }
    }

    [Test]
    public async Task ReversedDragSnapsToCellsAndUsesRowHeightsForModPreview()
    {
        var tile = Tile(30001, "CoralMod:Cabinet");
        var model = new SpriteSheetEditorViewModel(tile);
        model.CoordinateHeightsText = "16, 18";
        await Assert.That(model.BoundsOf(model.SelectedFrame!).Height).IsEqualTo(36);
        model.CoordinateHeightsText = "16, ";
        await Assert.That(model.BoundsOf(model.SelectedFrame!).Height).IsEqualTo(34);
        var frame = model.Selection(200, 200, 19, 1, 52, 34);
        await Assert.That(frame.ToFrameProperty().UV).IsEqualTo(new Vector2Short(18, 0));
        await Assert.That(frame.ToFrameProperty().Size).IsEqualTo(new Vector2Short(2, 2));
        await Assert.That(frame.PixelWidth).IsEqualTo(34);
        await Assert.That(frame.PixelHeight).IsEqualTo(34);
        await Assert.That(ModPreviewKey.ForTile(tile, heights: [16, 18])!.Value.Crop).IsEqualTo(new PixelRect(0, 0, 34, 36));
        tile.Frames![0].SourceRect = [10, 12, 24, 25];
        await Assert.That(ModPreviewKey.ForTile(tile)!.Value.Crop).IsEqualTo(new PixelRect(10, 12, 24, 25));
    }

    [Test]
    [Arguments(5, 22, 198, PreviewTextureType.TreeTops, 80, 80)]
    [Arguments(323, 110, 0, PreviewTextureType.PalmTreeTop, 80, 80)]
    [Arguments(583, 22, 198, PreviewTextureType.TreeTops, 116, 96)]
    [Arguments(698, 18, 0, PreviewTextureType.Tile, 36, 44)]
    public async Task BrowserUsesSharedSpecialPreviewConfiguration(int id, short u, short v,
        PreviewTextureType texture, int width, int height)
    {
        var source = Tile(id, "Special");
        source.Frames![0].UV = new(u, v);
        var sprite = new SpriteBrowserViewModel([source]).AllSheets.Single().Default;
        await Assert.That(sprite.PreviewConfig.TextureType).IsEqualTo(texture);
        await Assert.That(sprite.PreviewConfig.SourceRect!.Value.Width).IsEqualTo(width);
        await Assert.That(sprite.PreviewConfig.SourceRect!.Value.Height).IsEqualTo(height);
    }

    [Test]
    public void StandaloneCatalogMatchesUnmodifiedBrowserSheets()
    {
        var world = new World(14, 16, "Catalog") { Tiles = new Tile[16, 14] };
        var catalog = new TEdit.Editor.Interaction.SpriteCatalog(world);
        var browser = new SpriteBrowserViewModel(world);
        catalog.AllSheets.Select(s => (s.Tile, s.Styles.Count))
            .ShouldBe(browser.AllSheets.Select(s => (s.Tile, s.Styles.Count)));
        var style = catalog.AllSheets.Single(sheet => sheet.Tile == 5).Default;
        catalog.Pick(style);
        catalog.SelectedStyle.ShouldBeSameAs(style);
    }

    [Test]
    public async Task AutomaticBiomeFollowsCursorAndRespectsManualOverride()
    {
        var world = new World(14, 16, "Preview") { Tiles = new Tile[16, 14] };
        world.Tiles[3, 4].IsActive = true;
        world.Tiles[3, 4].Type = 199;
        var browser = new SpriteBrowserViewModel(world);
        browser.SelectedSheet = browser.Sheets.Single(sheet => sheet.Tile == 5);
        browser.UpdateBiome(3, 2);
        await Assert.That(browser.SelectedBiomeIndex).IsEqualTo(5);
        browser.AutoBiome = false;
        browser.SelectedBiomeIndex = 7;
        browser.UpdateBiome(2, 2);
        browser.Edit(browser.SelectedTile!, 0).Save();
        await Assert.That(browser.SelectedBiomeIndex).IsEqualTo(7);
        browser.AutoBiome = true;
        await Assert.That(browser.SelectedBiomeIndex).IsEqualTo(0);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task DragAddsAFrameAndSavePublishesItToTheBrowser()
    {
        var source = Tile(0, "Synthetic");
        var browser = new SpriteBrowserViewModel([source]);
        browser.SelectedSheet = browser.Sheets.Single();
        var editor = browser.Edit(source, 0);
        var dialog = new SpriteSheetEditorWindow(source, editor);
        try
        {
            dialog.Show();
            Dispatcher.UIThread.RunJobs();
            var image = dialog.FindControl<Image>("Sheet")!;
            await Assert.That(image.Source).IsNotNull();
            var origin = image.TranslatePoint(new Point(0, 0), dialog)!.Value;
            var from = origin + new Vector(40, 4);
            var to = origin + new Vector(90, 42);
            dialog.MouseDown(from, MouseButton.Left);
            dialog.MouseMove(to, RawInputModifiers.LeftMouseButton);
            dialog.MouseUp(to, MouseButton.Left);
            var add = dialog.FindControl<Button>("AddSelectionButton")!;
            await Assert.That(add.IsVisible).IsTrue();
            add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Assert.That(editor.Frames.Count).IsEqualTo(2);
            await Assert.That(editor.SelectedFrame!.UvX).IsEqualTo(18);
            await Assert.That(editor.SelectedFrame.SizeX).IsEqualTo(2);
            await Assert.That(editor.SelectedFrame.SizeY).IsEqualTo(2);
            var width = image.Width;
            dialog.MouseWheel(from, new Vector(0, 1), RawInputModifiers.Control);
            await Assert.That(image.Width > width).IsTrue();
            dialog.FindControl<Button>("SaveButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Assert.That(browser.Styles.Length).IsEqualTo(2);
            await Assert.That(source.Frames!).HasSingleItem();
        }
        finally { dialog.Close(); }
    }
}
