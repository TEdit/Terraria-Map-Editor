using Shouldly;
using TEdit.Editor;
using TEdit.Terraria;
using TEdit.Tests.Scripting;

namespace TEdit.Tests.Editor;

public class TargetMaskSwapTests
{
    [Test]
    [Arguments(MaskMode.Match)]
    [Arguments(MaskMode.NotMatching)]
    public void SwapTile_ExchangesValuesAndKeepsOtherSettings(MaskMode mode)
    {
        var picker = new TilePicker { PaintMode = PaintMode.TileAndWall, Tile = 1, Wall = 2, TilePaintActive = true };
        var mask = new TileMaskSettings
        {
            TileMaskMode = mode,
            TileMaskValue = 0,
            WallMaskMode = MaskMode.Match,
            WallMaskValue = 3,
            BrickStyleMaskMode = MaskMode.NotMatching,
            MaskPreset = MaskPreset.Custom
        };

        picker.TrySwapTargetAndMask(mask, wall: false).ShouldBeTrue();

        picker.Tile.ShouldBe(0);
        mask.TileMaskValue.ShouldBe(1);
        mask.TileMaskMode.ShouldBe(mode);
        picker.Wall.ShouldBe(2);
        picker.TilePaintActive.ShouldBeTrue();
        mask.WallMaskValue.ShouldBe(3);
        mask.WallMaskMode.ShouldBe(MaskMode.Match);
        mask.BrickStyleMaskMode.ShouldBe(MaskMode.NotMatching);
        mask.MaskPreset.ShouldBe(MaskPreset.Custom);

        picker.TrySwapTargetAndMask(mask, wall: false).ShouldBeTrue();
        picker.Tile.ShouldBe(1);
        mask.TileMaskValue.ShouldBe(0);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public void SwappingAnExactSample_UsesCustomAndKeepsTheOtherCriteria(bool wall)
    {
        var picker = new TilePicker { PaintMode = PaintMode.TileAndWall, Tile = 1, Wall = 2 };
        var sample = new Tile
        {
            IsActive = true,
            Type = 0,
            Wall = 3,
            BrickStyle = BrickStyle.HalfBrick,
            TileColor = 4,
            WallColor = 8,
            WireRed = true,
            LiquidType = LiquidType.Honey,
            LiquidAmount = 30
        };
        var mask = new TileMaskSettings();
        mask.SetFromTile(sample);

        picker.TrySwapTargetAndMask(mask, wall).ShouldBeTrue();

        mask.MaskPreset.ShouldBe(MaskPreset.Custom);
        mask.Passes(sample).ShouldBeFalse();
        if (wall)
            sample.Wall = 2;
        else
            sample.Type = 1;
        mask.Passes(sample).ShouldBeTrue();

        sample.WireRed = false;
        mask.Passes(sample).ShouldBeFalse();
    }

    [Test]
    public void IdenticalTargetAndMask_KeepTheExactSample()
    {
        var picker = new TilePicker { PaintMode = PaintMode.TileAndWall, Tile = 1 };
        var mask = new TileMaskSettings();
        mask.SetFromTile(new Tile { IsActive = true, Type = 1 });

        picker.TrySwapTargetAndMask(mask, wall: false).ShouldBeFalse();

        mask.MaskPreset.ShouldBe(MaskPreset.ExactMatch);
    }

    [Test]
    [Arguments(MaskMode.Off, 0)]
    [Arguments(MaskMode.Empty, -1)]
    [Arguments(MaskMode.Match, (int)TileType.Chest)]
    public void SwapTile_SkipsAnUnusedOrUnpaintableMaskValue(MaskMode mode, int tile)
    {
        var picker = new TilePicker { PaintMode = PaintMode.TileAndWall, Tile = 1 };
        var mask = new TileMaskSettings { TileMaskMode = mode, TileMaskValue = tile };

        picker.TrySwapTargetAndMask(mask, wall: false).ShouldBeFalse();

        picker.Tile.ShouldBe(1);
        mask.TileMaskValue.ShouldBe(tile);
        mask.TileMaskMode.ShouldBe(mode);
    }

    [Test]
    [Arguments(PaintMode.TileAndWall, true)]
    [Arguments(PaintMode.Liquid, false)]
    public void SwapWall_SkipsAModeThatIgnoresThePaintTarget(PaintMode paintMode, bool erasing)
    {
        var picker = new TilePicker { PaintMode = paintMode, IsEraser = erasing, Wall = 2 };
        var mask = new TileMaskSettings { WallMaskMode = MaskMode.Match, WallMaskValue = 3 };

        picker.TrySwapTargetAndMask(mask, wall: true).ShouldBeFalse();

        picker.Wall.ShouldBe(2);
        mask.WallMaskValue.ShouldBe(3);
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public void SwappingExplicitEmpty_ClearsOnlyTheSelectedMaterial(bool wall, bool replaceAll)
    {
        var picker = new TilePicker
        {
            PaintMode = PaintMode.TileAndWall,
            TileStyleActive = !wall,
            WallStyleActive = wall,
            Tile = 1,
            Wall = 2
        };
        var mask = new TileMaskSettings
        {
            TileMaskMode = wall ? MaskMode.Off : MaskMode.Match,
            TileMaskValue = -1,
            WallMaskMode = wall ? MaskMode.Match : MaskMode.Off,
            WallMaskValue = 0
        };
        var world = new World(8, 8, "Target and mask swap") { Tiles = new Tile[8, 8] };
        world.Tiles[1, 1] = new Tile { IsActive = true, Type = 1, Wall = 2 };
        world.Tiles[2, 2] = new Tile { IsActive = true, Type = 0, Wall = 3 };
        using var editor = new WorldEditor(picker, mask, world, new Selection(), new NoOpUndoManager(), null);

        picker.TrySwapTargetAndMask(mask, wall).ShouldBeTrue();

        if (replaceAll)
            editor.ReplaceAll().ShouldBeTrue();
        else
        {
            editor.SetPixel(1, 1);
            editor.SetPixel(2, 2);
        }

        world.Tiles[1, 1].IsActive.ShouldBe(wall);
        world.Tiles[1, 1].Wall.ShouldBe((ushort)(wall ? 0 : 2));
        world.Tiles[2, 2].IsActive.ShouldBeTrue();
        world.Tiles[2, 2].Type.ShouldBe((ushort)0);
        world.Tiles[2, 2].Wall.ShouldBe((ushort)3);
    }
}
