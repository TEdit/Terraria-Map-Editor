using TUnit.Assertions.Enums;
using Avalonia.Controls;
using Avalonia.VisualTree;
using TEdit.Editor.Clipboard;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit5.Services.Plugins;
using TEdit5.ViewModels;
using TEdit5.Views.Plugins;

namespace TEdit5.Tests.Plugins;

public class TerrainToolTests
{
    private static DocumentViewModel Create()
    {
        var tools = new ToolSelectionViewModel([]);
        var world = new World(90, 120, nameof(TerrainToolTests))
        {
            Tiles = new Tile[120, 90], Version = WorldConfiguration.CompatibleVersion
        };
        return new DocumentViewModel(world, tools, tools.TilePicker);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task ShuffleKeepsLayersAndProtectedSupportsAndUndoesOnce()
    {
        using var doc = Create();
        var tiles = doc.World.Tiles;
        for (int x = 20; x < 70; x++)
            tiles[x, 40] = new Tile { Type = (ushort)(x % 2), IsActive = true, WireBlue = x % 2 == 0, Wall = (ushort)x };
        tiles[24, 39] = new Tile { IsActive = true, Type = 21 };
        var original = (Tile[,])tiles.Clone();
        doc.Selection.SetRectangle(new(20, 40), new(69, 40));
        await TerrainTools.ShuffleAsync(doc, new(763, true, true, true, false, true, 100, true, false, false));
        await Assert.That(doc.UndoManager.History).HasSingleItem();
        await Assert.That(Enumerable.Range(20, 50).Count(x => tiles[x, 40].Type == 1)).IsEqualTo(25);
        await Assert.That(tiles[24, 40]).IsEqualTo(original[24, 40]);
        for (int x = 20; x < 70; x++)
        {
            await Assert.That(tiles[x, 40].Wall).IsEqualTo(original[x, 40].Wall);
            await Assert.That(tiles[x, 40].WireBlue).IsEqualTo(original[x, 40].WireBlue);
        }
        doc.NavigateHistory(0);
        for (int x = 20; x < 70; x++) await Assert.That(tiles[x, 40]).IsEqualTo(original[x, 40]);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task WholeCellShuffleSamplesOnceAndMarksDirtyWithoutUndo()
    {
        using var doc = Create();
        var tiles = doc.World.Tiles;
        for (int x = 0; x < 60; x++) tiles[x, 0].Wall = (ushort)(x + 1);
        doc.Selection.SetRectangle(new(0, 0), new(59, 0));
        await TerrainTools.ShuffleAsync(doc, new(55, true, false, false, false, false, 55, true, false, true));
        await Assert.That(Enumerable.Range(0, 60).Select(x => (int)tiles[x, 0].Wall).Order()).IsEquivalentTo(Enumerable.Range(1, 60), CollectionOrdering.Matching);
        await Assert.That(doc.IsModified).IsTrue();
        await Assert.That(doc.UndoManager.History).IsEmpty();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task RandomizerHandlesTopAndBottomSupportsAndSelection()
    {
        using var doc = Create();
        var tiles = doc.World.Tiles;
        tiles[2, 0] = new Tile { Type = 52, IsActive = true };
        tiles[2, 89] = new Tile { Type = 80, IsActive = true };
        tiles[1, 0] = new Tile { Type = 1, IsActive = true, Wall = 1 };
        doc.Selection.SetRectangle(new(2, 0), new(2, 89));
        await TerrainTools.RandomizeAsync(doc, new(3, true, true, true, true, true, true));
        await Assert.That(doc.UndoManager.History).HasSingleItem();
        await Assert.That(tiles[2, 0].Type).IsNotEqualTo(52);
        await Assert.That(tiles[2, 89].Type).IsNotEqualTo(80);
        await Assert.That(tiles[1, 0].Type).IsEqualTo(1);
        await Assert.That(tiles[1, 0].Wall).IsEqualTo(1);
        doc.NavigateHistory(0);
        await Assert.That(tiles[2, 0].Type).IsEqualTo(52);
        await Assert.That(tiles[2, 89].Type).IsEqualTo(80);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task RemoveMatchesSelectionPreservesForegroundPaintAndRestoresUndo()
    {
        using var doc = Create();
        var tiles = doc.World.Tiles;
        var stone = new Tile { IsActive = true, Type = 1, Wall = 1, TileColor = 4, WallColor = 3 };
        tiles[0, 0] = tiles[1, 0] = stone;
        doc.Selection.SetRectangle(new(1, 0), new(1, 0));
        int removed = await TerrainTools.RemoveAsync(doc, "", WorldConfiguration.WallProperties[1].Name);
        await Assert.That(removed).IsEqualTo(1);
        await Assert.That(tiles[1, 0].Wall).IsEqualTo(0);
        await Assert.That(tiles[1, 0].WallColor).IsEqualTo(0);
        await Assert.That(tiles[1, 0].TileColor).IsEqualTo(4);
        await Assert.That(tiles[0, 0]).IsEqualTo(stone);
        doc.NavigateHistory(0);
        await Assert.That(tiles[1, 0]).IsEqualTo(stone);
        await Assert.That(await TerrainTools.RemoveAsync(doc, WorldConfiguration.TileProperties[1].Name, "")).IsEqualTo(1);
        await Assert.That(tiles[1, 0].IsActive).IsFalse();
        await Assert.That(tiles[1, 0].Wall).IsEqualTo(1);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task OreUsesChosenTiersAndHonorsAshAndBounds()
    {
        using var doc = Create();
        var tiles = doc.World.Tiles;
        for (int x = 0; x < 120; x++)
            for (int y = 0; y < 90; y++)
                tiles[x, y] = new Tile { Type = (ushort)(x < 90 ? 1 : 57), IsActive = true };
        doc.Selection.SetRectangle(new(20, 0), new(119, 89));
        await TerrainTools.OreAsync(doc, [166], true, true, false, 2);
        await Assert.That(doc.UndoManager.History).HasSingleItem();
        var ore = tiles.Cast<Tile>().Count(t => t.Type == 166);
        await Assert.That(ore > 0).IsTrue();
        await Assert.That(tiles.Cast<Tile>().Count(t => t.Type == 57)).IsEqualTo(2700);
        for (int x = 0; x < 20; x++)
            for (int y = 0; y < 90; y++) await Assert.That(tiles[x, y].Type).IsEqualTo(1);
        doc.NavigateHistory(0);
        await Assert.That(tiles.Cast<Tile>()).DoesNotContain(tile => tile.Type == 166);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task StatuesUseActualFramesSpacingWrapAndAlignment()
    {
        var result = StatueGenerator.Generate("ab c", 1, 2, 2, StatueAlignment.Right);
        await Assert.That(result.Size.X).IsEqualTo(6);
        await Assert.That(result.Size.Y).IsEqualTo(7);
        await Assert.That(result.Tiles[0, 0].Type).IsEqualTo(337);
        await Assert.That(result.Tiles[2, 0].IsActive).IsFalse();
        await Assert.That(result.Tiles[0, 4].IsActive).IsFalse();
        await Assert.That(result.Tiles[4, 4].Type).IsEqualTo(337);
        await Assert.That(result.Tiles[4, 4].GetUV()).IsNotEqualTo(result.Tiles[0, 0].GetUV());
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task HouseSharesOneRoofVariantAndRejectsInvalidBounds()
    {
        var source = new ClipboardBuffer(new(4, 4));
        for (int x = 0; x < 4; x++)
            for (int y = 0; y < 4; y++) source.Tiles[x, y].Type = (ushort)(y + 1);
        var layout = new HouseLayout
        {
            Count = 2,
            Rooms = [new("room", 0, 1, 2, 1)],
            Roofs = [new("left", 0, 0, 2, 1), new("right", 2, 0, 2, 1)]
        };
        var template = new HouseTemplate("house", source, layout);
        var result = template.Generate(new Random(7));
        await Assert.That(result.Size.Y).IsEqualTo(2);
        await Assert.That(result.Tiles[3, 0].Type).IsEqualTo(result.Tiles[0, 0].Type);
        await Assert.That(result.Tiles[0, 1].Type is 2 or 4).IsTrue();
        await Assert.That(result.Tiles[3, 1].Type).IsEqualTo(0);
        layout.Rooms.Add(new("bad", 0, 1, 2, 2));
        await Assert.That(() => template.Generate(new Random(1))).ThrowsExactly<InvalidDataException>();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task CompactOreDialogHasScrollableTiersAndVisibleActionsAndCancelDoesNothing()
    {
        using var doc = Create();
        var owner = new Window { Width = 355, Height = 360 };
        try
        {
            owner.Show();
            var task = TerrainDialogs.GenerateOreAsync(owner, doc);
            var dialog = owner.OwnedWindows.OfType<TerrainDialogs>().ShouldHaveSingleItem();
            dialog.UpdateLayout();
            var scroller = dialog.GetVisualDescendants().OfType<ScrollViewer>().First();
            await Assert.That(scroller.Extent.Height > scroller.Viewport.Height).IsTrue();
            await Assert.That(dialog.Submit.Bounds.Width > 0).IsTrue();
            await Assert.That(dialog.Actions.Bounds.Bottom <= dialog.Bounds.Height).IsTrue();
            var radios = dialog.GetVisualDescendants().OfType<RadioButton>().ToArray();
            await Assert.That(radios.Length).IsEqualTo(32);
            await Assert.That(radios.Count(r => r.IsChecked == true)).IsEqualTo(8);
            await Assert.That(radios.Count(r => r.IsChecked == true && (r.Content as TextBlock)?.Text == Language.common_both)).IsEqualTo(4);
            dialog.Close(false);
            await task;
            await Assert.That(doc.UndoManager.History).IsEmpty();
            await Assert.That(doc.IsModified).IsFalse();
        }
        finally { owner.Close(); }
    }
}
