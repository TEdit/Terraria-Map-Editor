using TEdit.Render;
using TEdit.Terraria;
using Shouldly;

namespace TEdit.Tests.Render;

public class ContributionPaintTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public void UnknownPaint_UsesUnpaintedColorWithoutChangingStoredId(bool wall)
    {
        WorldConfiguration.Initialize();
        int count = WorldConfiguration.PaintProperties.Count;
        count.ShouldBeInRange(1, 255);
        foreach (byte paint in new[] { (byte)count, byte.MaxValue })
        {
            var tile = new Tile { IsActive = !wall, Type = 1, Wall = 1 };
            var expected = PixelMap.GetTileColor(tile, default, showTile: !wall);
            if (wall) tile.WallColor = paint;
            else tile.TileColor = paint;
            PixelMap.GetTileColor(tile, default, showTile: !wall).ShouldBe(expected);
            (wall ? tile.WallColor : tile.TileColor).ShouldBe(paint);
        }
    }
}
