using Shouldly;
using TEdit.Geometry;
using TEdit.Terraria.Objects;

namespace TEdit.Terraria.Tests.Objects;

public class SpritePlacementTests
{
    [Test]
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

        tiles[0, 0].ShouldBe(new Vector2Short(18, 1440));
        tiles[0, 1].ShouldBe(new Vector2Short(18, 1458));
    }

    [Test]
    [Arguments(144, BrickStyle.SlopeTopRight)]
    [Arguments(180, BrickStyle.SlopeTopLeft)]
    [Arguments(216, BrickStyle.HalfBrick)]
    [Arguments(414, BrickStyle.SlopeTopRight)]
    [Arguments(432, BrickStyle.SlopeTopLeft)]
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

        loaded.U.ShouldBe(frame);
        loaded.BrickStyle.ShouldBe(expected);
    }
}
