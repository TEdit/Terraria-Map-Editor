using Avalonia.Controls;
using Avalonia.Headless.XUnit;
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

    [AvaloniaFact]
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
        Assert.Single(doc.UndoManager.History);
        Assert.Equal(25, Enumerable.Range(20, 50).Count(x => tiles[x, 40].Type == 1));
        Assert.Equal(original[24, 40], tiles[24, 40]);
        for (int x = 20; x < 70; x++)
        {
            Assert.Equal(original[x, 40].Wall, tiles[x, 40].Wall);
            Assert.Equal(original[x, 40].WireBlue, tiles[x, 40].WireBlue);
        }
        doc.NavigateHistory(0);
        for (int x = 20; x < 70; x++) Assert.Equal(original[x, 40], tiles[x, 40]);
    }

    [AvaloniaFact]
    public async Task WholeCellShuffleSamplesOnceAndMarksDirtyWithoutUndo()
    {
        using var doc = Create();
        var tiles = doc.World.Tiles;
        for (int x = 0; x < 60; x++) tiles[x, 0].Wall = (ushort)(x + 1);
        doc.Selection.SetRectangle(new(0, 0), new(59, 0));
        await TerrainTools.ShuffleAsync(doc, new(55, true, false, false, false, false, 55, true, false, true));
        Assert.Equal(Enumerable.Range(1, 60), Enumerable.Range(0, 60).Select(x => (int)tiles[x, 0].Wall).Order());
        Assert.True(doc.IsModified);
        Assert.Empty(doc.UndoManager.History);
    }

    [AvaloniaFact]
    public async Task RandomizerHandlesTopAndBottomSupportsAndSelection()
    {
        using var doc = Create();
        var tiles = doc.World.Tiles;
        tiles[2, 0] = new Tile { Type = 52, IsActive = true };
        tiles[2, 89] = new Tile { Type = 80, IsActive = true };
        tiles[1, 0] = new Tile { Type = 1, IsActive = true, Wall = 1 };
        doc.Selection.SetRectangle(new(2, 0), new(2, 89));
        await TerrainTools.RandomizeAsync(doc, new(3, true, true, true, true, true, true));
        Assert.Single(doc.UndoManager.History);
        Assert.NotEqual(52, tiles[2, 0].Type);
        Assert.NotEqual(80, tiles[2, 89].Type);
        Assert.Equal(1, tiles[1, 0].Type);
        Assert.Equal(1, tiles[1, 0].Wall);
        doc.NavigateHistory(0);
        Assert.Equal(52, tiles[2, 0].Type);
        Assert.Equal(80, tiles[2, 89].Type);
    }

    [AvaloniaFact]
    public async Task RemoveMatchesSelectionPreservesForegroundPaintAndRestoresUndo()
    {
        using var doc = Create();
        var tiles = doc.World.Tiles;
        var stone = new Tile { IsActive = true, Type = 1, Wall = 1, TileColor = 4, WallColor = 3 };
        tiles[0, 0] = tiles[1, 0] = stone;
        doc.Selection.SetRectangle(new(1, 0), new(1, 0));
        int removed = await TerrainTools.RemoveAsync(doc, "", WorldConfiguration.WallProperties[1].Name);
        Assert.Equal(1, removed);
        Assert.Equal(0, tiles[1, 0].Wall);
        Assert.Equal(0, tiles[1, 0].WallColor);
        Assert.Equal(4, tiles[1, 0].TileColor);
        Assert.Equal(stone, tiles[0, 0]);
        doc.NavigateHistory(0);
        Assert.Equal(stone, tiles[1, 0]);
        Assert.Equal(1, await TerrainTools.RemoveAsync(doc, WorldConfiguration.TileProperties[1].Name, ""));
        Assert.False(tiles[1, 0].IsActive);
        Assert.Equal(1, tiles[1, 0].Wall);
    }

    [AvaloniaFact]
    public async Task OreUsesChosenTiersAndHonorsAshAndBounds()
    {
        using var doc = Create();
        var tiles = doc.World.Tiles;
        for (int x = 0; x < 120; x++)
            for (int y = 0; y < 90; y++)
                tiles[x, y] = new Tile { Type = (ushort)(x < 90 ? 1 : 57), IsActive = true };
        doc.Selection.SetRectangle(new(20, 0), new(119, 89));
        await TerrainTools.OreAsync(doc, [166], true, true, false, 2);
        Assert.Single(doc.UndoManager.History);
        var ore = tiles.Cast<Tile>().Count(t => t.Type == 166);
        Assert.True(ore > 0);
        Assert.Equal(2700, tiles.Cast<Tile>().Count(t => t.Type == 57));
        for (int x = 0; x < 20; x++)
            for (int y = 0; y < 90; y++) Assert.Equal(1, tiles[x, y].Type);
        doc.NavigateHistory(0);
        Assert.DoesNotContain(tiles.Cast<Tile>(), tile => tile.Type == 166);
    }

    [AvaloniaFact]
    public void StatuesUseActualFramesSpacingWrapAndAlignment()
    {
        var result = StatueGenerator.Generate("ab c", 1, 2, 2, StatueAlignment.Right);
        Assert.Equal(6, result.Size.X);
        Assert.Equal(7, result.Size.Y);
        Assert.Equal(337, result.Tiles[0, 0].Type);
        Assert.False(result.Tiles[2, 0].IsActive);
        Assert.False(result.Tiles[0, 4].IsActive);
        Assert.Equal(337, result.Tiles[4, 4].Type);
        Assert.NotEqual(result.Tiles[0, 0].GetUV(), result.Tiles[4, 4].GetUV());
    }

    [AvaloniaFact]
    public void HouseSharesOneRoofVariantAndRejectsInvalidBounds()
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
        Assert.Equal(2, result.Size.Y);
        Assert.Equal(result.Tiles[0, 0].Type, result.Tiles[3, 0].Type);
        Assert.True(result.Tiles[0, 1].Type is 2 or 4);
        Assert.Equal(0, result.Tiles[3, 1].Type);
        layout.Rooms.Add(new("bad", 0, 1, 2, 2));
        Assert.Throws<InvalidDataException>(() => template.Generate(new Random(1)));
    }

    [AvaloniaFact]
    public async Task CompactOreDialogHasScrollableTiersAndVisibleActionsAndCancelDoesNothing()
    {
        using var doc = Create();
        var owner = new Window { Width = 355, Height = 360 };
        try
        {
            owner.Show();
            var task = TerrainDialogs.GenerateOreAsync(owner, doc);
            var dialog = Assert.Single(owner.OwnedWindows.OfType<TerrainDialogs>());
            dialog.UpdateLayout();
            var scroller = dialog.GetVisualDescendants().OfType<ScrollViewer>().First();
            Assert.True(scroller.Extent.Height > scroller.Viewport.Height);
            Assert.True(dialog.Submit.Bounds.Width > 0);
            Assert.True(dialog.Actions.Bounds.Bottom <= dialog.Bounds.Height);
            var radios = dialog.GetVisualDescendants().OfType<RadioButton>().ToArray();
            Assert.Equal(32, radios.Length);
            Assert.Equal(8, radios.Count(r => r.IsChecked == true));
            Assert.Equal(4, radios.Count(r => r.IsChecked == true && (r.Content as TextBlock)?.Text == Language.common_both));
            dialog.Close(false);
            await task;
            Assert.Empty(doc.UndoManager.History);
            Assert.False(doc.IsModified);
        }
        finally { owner.Close(); }
    }
}
