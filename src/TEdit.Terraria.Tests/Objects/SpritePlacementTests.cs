using TEdit.Geometry;
using TEdit.Terraria.Objects;

namespace TEdit.Terraria.Tests.Objects;

public class SpritePlacementTests
{
    [Fact]
    public void CrystalChairUsesTerrariasLowerFrameOffset()
    {
        var sprite = new SpriteItem
        {
            Tile = (ushort)TileType.Chair,
            UV = new Vector2Short(18, 1440),
            SizeTiles = new Vector2Short(1, 2),
            SizePixelsInterval = new Vector2Short(18, 20),
        };

        var tiles = sprite.GetTiles();

        Assert.Equal(new Vector2Short(18, 1440), tiles[0, 0]);
        Assert.Equal(new Vector2Short(18, 1458), tiles[0, 1]);
    }

    [Theory]
    [InlineData(144, BrickStyle.SlopeTopRight)]
    [InlineData(180, BrickStyle.SlopeTopLeft)]
    [InlineData(216, BrickStyle.HalfBrick)]
    [InlineData(414, BrickStyle.SlopeTopRight)]
    [InlineData(432, BrickStyle.SlopeTopLeft)]
    public void PlatformSpriteRetainsItsShapeInWorldData(short frame, BrickStyle expected)
    {
        const int version = 329;
        var tile = new Tile { Type = (ushort)TileType.Platform, IsActive = true, BrickStyle = BrickStyle.HalfBrick };
        tile.SetFrame(frame, 18);
        var framed = new bool[tile.Type + 1];
        framed[tile.Type] = true;

        byte[] bytes = World.SerializeTileData(tile, version, tile.Type, 0, framed, out int end, out int start);
        using var reader = new BinaryReader(new MemoryStream(bytes, start, end - start));
        Tile loaded = World.DeserializeTileData(reader, framed, version, out _);

        Assert.Equal(frame, loaded.U);
        Assert.Equal(expected, loaded.BrickStyle);
    }
}
