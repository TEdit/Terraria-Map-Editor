using Shouldly;
using TEdit.Editor;
using TEdit.Geometry;
using TEdit.Terraria;
using TEdit.Terraria.DataModel;
using TEdit.Terraria.Objects;

namespace TEdit.Tests.Editor;

[NotInParallel(nameof(MorphBiomeDataApplier))]
public class MorphTileExclusionTests
{
    private static readonly Vector2Int32 Anchor = new(1, 1);

    [Test]
    public void ExcludedForegroundTileKeepsItsPropertiesWhileWallsAndOtherTilesMorph()
    {
        var world = CreateWorld();
        world.Tiles[1, 1] = new Tile
        {
            IsActive = true,
            Type = 1,
            TileColor = 6,
            BrickStyle = BrickStyle.HalfBrick,
            FullBrightBlock = true,
            Wall = 1
        };
        world.Tiles[2, 1] = new Tile { IsActive = true, Type = 2, Wall = 1 };

        var biome = new MorphBiomeData
        {
            MorphTiles = [new() { SourceIds = [1, 2], Default = new() { SkyId = 25 } }],
            MorphWalls = [new() { SourceIds = [1], Default = new() { SkyId = 2 } }]
        };
        var morpher = MorphBiomeDataApplier.GetMorpher(biome);
        var options = new MorphToolOptions { EnableMoss = false };
        var expected = world.Tiles[1, 1];
        expected.Wall = 2;
        var exclusions = new HashSet<ushort> { 1, 53 };

        Apply(morpher, options, world, Anchor, exclusions);
        Apply(morpher, options, world, new(2, 1), exclusions);

        world.Tiles[1, 1].ShouldBe(expected);
        world.Tiles[2, 1].Type.ShouldBe((ushort)25);
        world.Tiles[2, 1].Wall.ShouldBe((ushort)2);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public void ExcludedFramedTileSkipsDeletionAndFrameOffsets(bool delete)
    {
        var world = CreateWorld();
        var chest = new Tile { IsActive = true, Type = (ushort)TileType.Chest, U = 0, V = 0 };
        world.Tiles[1, 1] = chest;
        world.Tiles[2, 1] = chest;

        var morpher = MorphBiomeDataApplier.GetMorpher(new MorphBiomeData
        {
            MorphTiles =
            [
                new()
                {
                    SourceIds = [chest.Type],
                    Delete = delete,
                    SpriteOffsets = [new() { MinU = 0, MaxU = 0, OffsetU = 36 }]
                }
            ]
        });
        var options = new MorphToolOptions { EnableMoss = false };
        Apply(morpher, options, world, Anchor, new HashSet<ushort> { chest.Type });
        Apply(morpher, options, world, new(2, 1));

        world.Tiles[1, 1].ShouldBe(chest);
        if (delete)
            world.Tiles[2, 1].IsActive.ShouldBeFalse();
        else
            world.Tiles[2, 1].U.ShouldBe((short)36);
    }

    [Test]
    public void ExcludedMossDoesNotGrowPlantsOnNeighbors()
    {
        var world = CreateWorld();
        world.Tiles[1, 1] = new Tile { IsActive = true, Type = 179 };
        var morpher = MorphBiomeDataApplier.GetMorpher(new MorphBiomeData());
        var options = new MorphToolOptions { MossType = 179 };

        Apply(morpher, options, world, Anchor, new HashSet<ushort> { 179 }).ShouldBeNull();
        world.Tiles[1, 0].IsActive.ShouldBeFalse();

        var plants = Apply(morpher, options, world, Anchor);
        plants.ShouldNotBeNull();
        plants.Count.ShouldBe(4);
        world.Tiles[1, 0].Type.ShouldBe((ushort)184);
    }

    [Test]
    [Arguments(1, 1)]
    [Arguments(3, 2)]
    public void ReplacementLeavesSpriteIntactWhenEitherFootprintContainsAnExcludedTile(short targetWidth, int protectedOffset)
    {
        var world = CreateWorld();
        var sourceSheet = CreateSpriteSheet(65000, 2);
        var targetSheet = CreateSpriteSheet(65001, targetWidth);
        var morpher = MorphBiomeDataApplier.GetMorpher(new MorphBiomeData
        {
            MorphTiles =
            [
                new()
                {
                    SourceIds = [sourceSheet.Tile],
                    SpriteReplacement = new() { TargetTileId = targetSheet.Tile }
                }
            ],
            MorphWalls = [new() { SourceIds = [1], Default = new() { SkyId = 2 } }]
        });

        var options = new MorphToolOptions { EnableMoss = false };
        lock (WorldConfiguration.Sprites2Lock)
        {
            WorldConfiguration.Sprites2.Add(sourceSheet);
            WorldConfiguration.Sprites2.Add(targetSheet);
            try
            {
                SpritePlacer.Place(sourceSheet.Default, Anchor.X, Anchor.Y, world);
                world.Tiles[1, 1].Wall = 1;
                Apply(morpher, options, world, new(2, 1)).ShouldBeNull();
                world.Tiles[2, 1].Type.ShouldBe(sourceSheet.Tile);

                int protectedX = Anchor.X + protectedOffset;
                var protectedTile = new Tile { IsActive = true, Type = 1, TileColor = 6 };
                world.Tiles[protectedX, Anchor.Y] = protectedTile;

                Apply(morpher, options, world, Anchor, new HashSet<ushort> { protectedTile.Type }).ShouldBeNull();
                world.Tiles[1, 1].Type.ShouldBe(sourceSheet.Tile);
                world.Tiles[1, 1].Wall.ShouldBe((ushort)2);
                world.Tiles[protectedX, Anchor.Y].ShouldBe(protectedTile);

                Apply(morpher, options, world, Anchor).ShouldNotBeNull();
                world.Tiles[1, 1].Type.ShouldBe(targetSheet.Tile);
            }
            finally
            {
                WorldConfiguration.Sprites2.Remove(sourceSheet);
                WorldConfiguration.Sprites2.Remove(targetSheet);
            }
        }
    }

    private static SpriteSheet CreateSpriteSheet(ushort tile, short width)
    {
        var sheet = new SpriteSheet { Tile = tile };
        sheet.Styles.Add(new SpriteItem
        {
            Tile = tile,
            SizeTiles = new(width, 1),
            SizePixelsInterval = new(18, 18)
        });
        return sheet;
    }

    private static World CreateWorld() => new(5, 4, "Morph exclusion", 1) { Tiles = new Tile[5, 4] };

    private static List<Vector2Int32> Apply(MorphBiomeDataApplier morpher, MorphToolOptions options, World world,
        Vector2Int32 position, IReadOnlySet<ushort>? exclusions = null) =>
        morpher.ApplyMorph(options, world, ref world.Tiles[position.X, position.Y], MorphLevel.Sky, position, exclusions);
}
