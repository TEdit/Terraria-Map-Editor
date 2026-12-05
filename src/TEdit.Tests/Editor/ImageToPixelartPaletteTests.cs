using System.IO;
using TEdit.Editor.Clipboard;
using TEdit.Editor.Plugins;
using TEdit.Geometry;
using TEdit.Terraria;
using Xunit;

namespace TEdit.Tests.Editor;

public class ImageToPixelartPaletteTests
{
    [Theory]
    [InlineData(TileType.Traps, 1, 18)]
    [InlineData(TileType.Traps, 2, 90)]
    [InlineData(TileType.LogicGate, 5, 90)]
    public async Task BuildSafeVariantsUseTheCorrespondingGameFrame(TileType type, int variant, short expected)
    {
        using var stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "MapColors.xml"));
        var palette = await ImageToPixelartEditorViewModel.ReadDataAsync(stream, null);
        var entry = Assert.Single(palette, row => row.Type == "Tile" && row.Id == (int)type
            && row.SubId == variant && row.Paint == 0 && row.BuildSafe);
        var schematic = new ClipboardBuffer(new Vector2Int32(1, 1), true);

        entry.PlaceInSchematic(schematic, 0, 0);

        Assert.Equal(expected, schematic.Tiles[0, 0].V);
    }

    [Fact]
    public async Task InvisiblePlatformIsExcludedFromMapColors()
    {
        using var stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "MapColors.xml"));
        var palette = await ImageToPixelartEditorViewModel.ReadDataAsync(stream, null);

        Assert.Contains(palette, row => row.Type == "Tile" && row.Id == (int)TileType.Platform && row.SubId == 1);
        Assert.All(palette.Where(row => row.Type == "Tile" && row.Id == (int)TileType.Platform && row.SubId == 1),
            row => Assert.False(row.IsVisibleOnMap));
    }

    [Fact]
    public async Task NegativePaintWallUsesTerrariasDimmedColor()
    {
        using var stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "MapColors.xml"));
        var palette = await ImageToPixelartEditorViewModel.ReadDataAsync(stream, null);
        var stoneWall = Assert.Single(palette, entry => entry.Type == "Wall" && entry.Id == 1 && entry.Paint == 30);

        Assert.Equal("#FF656565", stoneWall.Color);
    }

    [Fact]
    public async Task LogicSensorSchematicRetainsItsPaletteStyleAndEntity()
    {
        using var stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "MapColors.xml"));
        var palette = await ImageToPixelartEditorViewModel.ReadDataAsync(stream, null);
        var sensor = Assert.Single(palette, entry => entry.Type == "Tile" && entry.Id == (int)TileType.LogicSensor
            && entry.SubId == 4 && entry.Paint == 0);
        var schematic = new ClipboardBuffer(new Vector2Int32(4, 4), true);

        sensor.PlaceInSchematic(schematic, 2, 3);

        Assert.Equal(72, schematic.Tiles[2, 3].V);
        var entity = Assert.Single(schematic.TileEntities);
        Assert.Equal(TileEntityType.LogicSensor, entity.EntityType);
        Assert.Equal(5, entity.LogicCheck);
        Assert.Equal(2, entity.PosX);
        Assert.Equal(3, entity.PosY);
    }
}
