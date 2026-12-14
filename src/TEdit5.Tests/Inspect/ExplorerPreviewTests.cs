using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using SkiaSharp;
using TEdit.Terraria;
using TEdit.Terraria.TModLoader;
using TEdit5.Controls;
using TEdit5.Editor;
using TEdit5.Services;
using TEdit5.ViewModels;

namespace TEdit5.Tests.Inspect;

[NotInParallel]
public class ExplorerPreviewTests
{
    private static World ModWorld(string mod)
    {
        var data = new TwldData
        {
            TileMap = [new() { ModName = mod, Name = "Ore" }],
            WallMap = [new() { ModName = mod, Name = "Wall" }],
            ModTileGrid = { [(0, 0)] = new() },
            ModWallGrid = { [(1, 0)] = new() }
        };
        var world = new World(4, 4, mod) { Tiles = new Tile[4, 4], TwldData = data };
        TwldFile.ApplyToWorld(world, data);
        world.Tiles[0, 0].FullBrightBlock = true;
        world.Tiles[1, 0].FullBrightWall = true;
        return world;
    }

    private static SKColor Expected(string name)
    {
        var c = TwldFile.GenerateModColor(name);
        return new SKColor(c.R, c.G, c.B);
    }

    private static void Check(SkiaMinimapRenderBox preview, World world)
    {
        preview.World = world;
        preview.Measure(new Size(4, 4));
        preview.Arrange(new Rect(0, 0, 4, 4));
        using var bitmap = new RenderTargetBitmap(new PixelSize(4, 4));
        bitmap.Render(preview);
        using var stream = new MemoryStream();
        bitmap.Save(stream, new PngBitmapEncoderOptions());
        using var image = SKBitmap.Decode(stream.ToArray());
        image.GetPixel(0, 0).ShouldBe(Expected(world.TwldData.TileMap[0].FullName));
        image.GetPixel(1, 0).ShouldBe(Expected(world.TwldData.WallMap[0].FullName));
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void ChangingPreviewWorldResolvesReusedVirtualIdsWithoutRegisteringThem()
    {
        var tiles = WorldConfiguration.TileProperties.ToArray();
        var walls = WorldConfiguration.WallProperties.ToArray();
        var preview = new SkiaMinimapRenderBox();
        var first = ModWorld("PreviewOne");
        Check(preview, first);
        Check(preview, ModWorld("PreviewTwo"));
        Check(preview, first);
        WorldConfiguration.TileProperties.ToArray().ShouldBe(tiles);
        WorldConfiguration.WallProperties.ToArray().ShouldBe(walls);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void PreviewLeavesOpenDocumentsColorsAndPickerEntriesIntact()
    {
        var open = ModWorld("OpenDocument");
        var tools = new ToolSelectionViewModel([new ArrowTool()]);
        using var shell = new MainWindowViewModel(new DocumentService(), tools);
        var tiles = WorldConfiguration.TileProperties;
        var walls = WorldConfiguration.WallProperties;
        var tileId = open.Tiles[0, 0].Type;
        var wallId = open.Tiles[1, 0].Wall;
        var oldTile = tiles.ElementAtOrDefault(tileId);
        var oldWall = walls.ElementAtOrDefault(wallId);
        var bricks = WorldConfiguration.TileBricks.Count;
        var tileMasks = WorldConfiguration.TileBricksMask.Count;
        var wallMasks = WorldConfiguration.WallPropertiesMask.Count;
        try
        {
            TwldFile.RegisterModProperties(open.TwldData);
            shell.ReplaceDocument(new DocumentViewModel(open, tools, tools.TilePicker));
            var tile = tiles[tileId];
            var wall = walls[wallId];
            var preview = new SkiaMinimapRenderBox();
            Check(preview, ModWorld("OtherDocument"));
            Check(preview, ModWorld("AnotherDocument"));
            shell.SelectedDocument!.World.ShouldBeSameAs(open);
            tiles[tileId].ShouldBeSameAs(tile);
            walls[wallId].ShouldBeSameAs(wall);
            tile.Color.ShouldBe(TwldFile.GenerateModColor("OpenDocument:Ore"));
            wall.Color.ShouldBe(TwldFile.GenerateModColor("OpenDocument:Wall"));
            WorldConfiguration.TileBricks.Count.ShouldBe(bricks + 1);
            WorldConfiguration.TileBricksMask.Count.ShouldBe(tileMasks + 1);
            WorldConfiguration.WallPropertiesMask.Count.ShouldBe(wallMasks + 1);
        }
        finally
        {
            if (oldTile != null) tiles[tileId] = oldTile;
            else if (tiles.Count > tileId) tiles.RemoveAt(tileId);
            if (oldWall != null) walls[wallId] = oldWall;
            else if (walls.Count > wallId) walls.RemoveAt(wallId);
            Trim(WorldConfiguration.TileBricks, bricks);
            Trim(WorldConfiguration.TileBricksMask, tileMasks);
            Trim(WorldConfiguration.WallPropertiesMask, wallMasks);
        }

        static void Trim<T>(IList<T> items, int count)
        {
            while (items.Count > count) items.RemoveAt(items.Count - 1);
        }
    }
}
