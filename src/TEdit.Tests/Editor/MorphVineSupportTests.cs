using Shouldly;
using TEdit.Editor;
using TEdit.Terraria;

namespace TEdit.Terraria.Tests.Editor;

public class MorphVineSupportTests
{
    [Test]
    [Arguments(52)]
    [Arguments(62)]
    [Arguments(115)]
    [Arguments(205)]
    [Arguments(382)]
    [Arguments(528)]
    [Arguments(636)]
    [Arguments(638)]
    public void AirBelow_TreatsVinesAsUnsupportedSpace(ushort vineTileId)
    {
        WorldConfiguration.TileProperties[vineTileId].IsSolid.ShouldBeFalse();

        var world = new World(3, 3, "Morph vine support test", 1);
        world.Tiles = new Tile[3, 3];
        world.Tiles[1, 2].IsActive = true;
        world.Tiles[1, 2].Type = vineTileId;

        MorphBiomeDataApplier.AirBelow(world, 1, 1).ShouldBeTrue();
    }
}
