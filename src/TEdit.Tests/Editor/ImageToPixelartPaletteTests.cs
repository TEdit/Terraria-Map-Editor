using System.IO;
using TEdit.Editor.Clipboard;
using TEdit.Editor.Plugins;
using TEdit.Geometry;
using TEdit.Terraria;
using Shouldly;

namespace TEdit.Tests.Editor;

public class ImageToPixelartPaletteTests
{
    [Test]
    [Arguments(TileType.Traps, 1, 18)]
    [Arguments(TileType.Traps, 2, 90)]
    [Arguments(TileType.LogicGate, 5, 90)]
    public async Task BuildSafeVariantsUseTheCorrespondingGameFrame(TileType type, int variant, short expected)
    {
        using var stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "MapColors.xml"));
        var palette = await ImageToPixelartEditorViewModel.ReadDataAsync(stream, null);
        var entry = palette.Where(row => row.Type == "Tile" && row.Id == (int)type
            && row.SubId == variant && row.Paint == 0 && row.BuildSafe).ShouldHaveSingleItem();
        var schematic = new ClipboardBuffer(new Vector2Int32(1, 1), true);

        entry.PlaceInSchematic(schematic, 0, 0);

        schematic.Tiles[0, 0].V.ShouldBe(expected);
    }

    [Test]
    public async Task InvisiblePlatformIsExcludedFromMapColors()
    {
        using var stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "MapColors.xml"));
        var palette = await ImageToPixelartEditorViewModel.ReadDataAsync(stream, null);

        palette.ShouldContain(row => row.Type == "Tile" && row.Id == (int)TileType.Platform && row.SubId == 1);
        foreach (var row in palette.Where(row => row.Type == "Tile" && row.Id == (int)TileType.Platform && row.SubId == 1)) row.IsVisibleOnMap.ShouldBeFalse();
    }

    [Test]
    public async Task NegativePaintWallUsesTerrariasDimmedColor()
    {
        using var stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "MapColors.xml"));
        var palette = await ImageToPixelartEditorViewModel.ReadDataAsync(stream, null);
        var stoneWall = palette.Where(entry => entry.Type == "Wall" && entry.Id == 1 && entry.Paint == 30).ShouldHaveSingleItem();

        stoneWall.Color.ShouldBe("#FF656565");
    }

    [Test]
    public async Task LogicSensorSchematicRetainsItsPaletteStyleAndEntity()
    {
        using var stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "MapColors.xml"));
        var palette = await ImageToPixelartEditorViewModel.ReadDataAsync(stream, null);
        var sensor = palette.Where(entry => entry.Type == "Tile" && entry.Id == (int)TileType.LogicSensor
            && entry.SubId == 4 && entry.Paint == 0).ShouldHaveSingleItem();
        var schematic = new ClipboardBuffer(new Vector2Int32(4, 4), true);

        sensor.PlaceInSchematic(schematic, 2, 3);

        schematic.Tiles[2, 3].V.ShouldBe((short)72);
        var entity = schematic.TileEntities.ShouldHaveSingleItem();
        entity.EntityType.ShouldBe(TileEntityType.LogicSensor);
        entity.LogicCheck.ShouldBe((byte)5);
        entity.PosX.ShouldBe((short)2);
        entity.PosY.ShouldBe((short)3);
    }
}
