using System;
using System.Runtime.CompilerServices;
using Shouldly;
using TEdit.Terraria.Objects;

namespace TEdit.Terraria.Tests.DataModel;

public class TileLayoutTests
{
    private delegate void Setter(ref Tile tile, bool value);

    private static readonly (string Name, Func<Tile, bool> Get, Setter Set, bool Compared)[] Flags =
    [
        ("Actuator", t => t.Actuator, (ref Tile t, bool v) => t.Actuator = v, true),
        ("InActive", t => t.InActive, (ref Tile t, bool v) => t.InActive = v, true),
        ("IsActive", t => t.IsActive, (ref Tile t, bool v) => t.IsActive = v, true),
        ("WireBlue", t => t.WireBlue, (ref Tile t, bool v) => t.WireBlue = v, true),
        ("WireGreen", t => t.WireGreen, (ref Tile t, bool v) => t.WireGreen = v, true),
        ("WireRed", t => t.WireRed, (ref Tile t, bool v) => t.WireRed = v, true),
        ("WireYellow", t => t.WireYellow, (ref Tile t, bool v) => t.WireYellow = v, true),
        ("InvisibleBlock", t => t.InvisibleBlock, (ref Tile t, bool v) => t.InvisibleBlock = v, true),
        ("InvisibleWall", t => t.InvisibleWall, (ref Tile t, bool v) => t.InvisibleWall = v, true),
        ("FullBrightBlock", t => t.FullBrightBlock, (ref Tile t, bool v) => t.FullBrightBlock = v, true),
        ("FullBrightWall", t => t.FullBrightWall, (ref Tile t, bool v) => t.FullBrightWall = v, true),
        ("v0_Lit", t => t.v0_Lit, (ref Tile t, bool v) => t.v0_Lit = v, false),
        ("hasLazyChecked", t => t.hasLazyChecked, (ref Tile t, bool v) => t.hasLazyChecked = v, false),
    ];

    [Test]
    public void Tile_Uses20Bytes() => Unsafe.SizeOf<Tile>().ShouldBe(20);

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public void EachFlag_ChangesOnlyItself(bool others)
    {
        foreach (var flag in Flags)
        {
            var tile = Filled(others);
            flag.Set(ref tile, !others);

            foreach (var other in Flags)
                other.Get(tile).ShouldBe(other.Name == flag.Name ? !others : others, $"{other.Name} after setting {flag.Name}");
            ShouldKeepFilledValues(tile);

            flag.Set(ref tile, others);
            tile.ShouldBe(Filled(others));
        }
    }

    [Test]
    public void Equality_ComparesSavedFlagsOnly()
    {
        foreach (var flag in Flags)
        {
            var left = Filled(false);
            var right = Filled(false);
            flag.Set(ref right, true);

            left.Equals(right).ShouldBe(!flag.Compared, flag.Name);
            if (!flag.Compared) right.GetHashCode().ShouldBe(left.GetHashCode(), flag.Name);
        }
    }

    [Test]
    public void Equality_ComparesEverySavedValue()
    {
        var tile = Filled(true);
        Tile[] changed =
        [
            tile with { Type = 1 }, tile with { U = 1 }, tile with { V = 1 }, tile with { Wall = 1 },
            tile with { LiquidAmount = 1 }, tile with { LiquidType = LiquidType.Water },
            tile with { TileColor = 1 }, tile with { WallColor = 1 }, tile with { BrickStyle = BrickStyle.Full },
        ];
        foreach (var other in changed) other.ShouldNotBe(tile);
    }

    [Test]
    public void Equality_IgnoresCaches()
    {
        var left = Filled(true);
        var right = Filled(true);
        right.ResetCache();

        right.ShouldBe(left);
        right.GetHashCode().ShouldBe(left.GetHashCode());
    }

    [Test]
    public void LazyMergeId_KeepsItsValueAndTheCheckedFlag()
    {
        foreach (bool isChecked in new[] { false, true })
        foreach (byte id in new byte[] { 0, 1, 15, 126, 0xFF })
        {
            var tile = new Tile { hasLazyChecked = isChecked, lazyMergeId = id };
            tile.lazyMergeId.ShouldBe(id);
            tile.hasLazyChecked.ShouldBe(isChecked);
        }
    }

    [Test]
    public void NewAndDefaultTiles_KeepTheirCacheValues()
    {
        var created = new Tile();
        created.uvTileCache.ShouldBe((ushort)0xFFFF);
        created.uvWallCache.ShouldBe((ushort)0xFFFF);
        created.lazyMergeId.ShouldBe((byte)0xFF);
        created.hasLazyChecked.ShouldBeFalse();
        created.IsEmpty.ShouldBeTrue();

        default(Tile).lazyMergeId.ShouldBe((byte)0);
        default(Tile).ShouldBe(created);
    }

    [Test]
    public void Wires_AreCounted()
    {
        for (int wires = 0; wires < 16; wires++)
        {
            var tile = new Tile
            {
                IsActive = true, Actuator = true, InvisibleBlock = true,
                WireRed = (wires & 1) != 0, WireGreen = (wires & 2) != 0,
                WireBlue = (wires & 4) != 0, WireYellow = (wires & 8) != 0,
            };
            int count = System.Numerics.BitOperations.PopCount((uint)wires);
            tile.HasWire.ShouldBe(count > 0);
            tile.HasMultipleWires.ShouldBe(count > 1);
        }
    }

    [Test]
    public void ValuesOutsideTheEnums_AreKept()
    {
        // Old files can hold values the enums do not name.
        var tile = new Tile { LiquidType = (LiquidType)200, BrickStyle = (BrickStyle)201, TileColor = 255, WallColor = 254 };
        ((byte)tile.LiquidType).ShouldBe((byte)200);
        ((byte)tile.BrickStyle).ShouldBe((byte)201);
        tile.TileColor.ShouldBe((byte)255);
        tile.WallColor.ShouldBe((byte)254);
    }

    private static Tile Filled(bool flags)
    {
        var tile = new Tile
        {
            Type = 0xABCD, U = -2, V = 0x1234, Wall = 0xFEDC, LiquidAmount = 200, LiquidType = LiquidType.Shimmer,
            TileColor = 30, WallColor = 31, BrickStyle = BrickStyle.SlopeBottomLeft,
            uvTileCache = 0x0102, uvWallCache = 0x0304, lazyMergeId = 13,
        };
        foreach (var flag in Flags) flag.Set(ref tile, flags);
        return tile;
    }

    private static void ShouldKeepFilledValues(Tile tile)
    {
        tile.Type.ShouldBe((ushort)0xABCD);
        tile.U.ShouldBe((short)-2);
        tile.V.ShouldBe((short)0x1234);
        tile.Wall.ShouldBe((ushort)0xFEDC);
        tile.LiquidAmount.ShouldBe((byte)200);
        tile.LiquidType.ShouldBe(LiquidType.Shimmer);
        tile.TileColor.ShouldBe((byte)30);
        tile.WallColor.ShouldBe((byte)31);
        tile.BrickStyle.ShouldBe(BrickStyle.SlopeBottomLeft);
        tile.uvTileCache.ShouldBe((ushort)0x0102);
        tile.uvWallCache.ShouldBe((ushort)0x0304);
        tile.lazyMergeId.ShouldBe((byte)13);
    }
}
