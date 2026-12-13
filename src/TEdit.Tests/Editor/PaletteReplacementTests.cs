using Shouldly;
using TEdit.Editor;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit.Tests.Scripting;
using TEdit.ViewModel;

namespace TEdit.Tests.Editor;

public class PaletteReplacementTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public void ReplaceGoldWithPlatinum_OnlyWritesEnabledTargets(bool writeWall)
    {
        const ushort gold = 8, platinum = 169, copper = 7;
        var picker = new TilePicker
        {
            PaintMode = PaintMode.TileAndWall,
            TileStyleActive = true, Tile = platinum,
            WallStyleActive = writeWall, Wall = 0,
            TilePaintActive = false, WallPaintActive = false,
            EnableTileCoating = false, EnableWallCoating = false
        };
        var mask = new TileMaskSettings
        {
            MaskPreset = MaskPreset.ExactMatch,
            TileMaskMode = MaskMode.Match, TileMaskValue = gold,
            WallMaskMode = MaskMode.Off
        };
        var world = new World(8, 8, "Palette") { Tiles = new Tile[8, 8] };
        Tile[] originals =
        [
            new() { IsActive = true, Type = gold, Wall = 8, WallColor = 7, InvisibleWall = true, FullBrightWall = true, WireRed = true, TileColor = 4 },
            new() { IsActive = true, Type = gold, Wall = 39, WallColor = 1, FullBrightWall = true, TileColor = 2 },
            new() { IsActive = true, Type = gold },
            new() { IsActive = true, Type = copper, Wall = 11, WallColor = 3 }
        ];
        for (int i = 0; i < originals.Length; i++) world.Tiles[i + 1, 1] = originals[i];
        using var editor = new WorldEditor(picker, mask, world, new Selection(), new NoOpUndoManager(), null);

        var targets = Language.tool_paint_tile_title;
        if (writeWall) targets += " · " + Language.tool_paint_wall_title;
        PaletteTargets.Describe(picker).ShouldBe(string.Format(Language.palette_changes, targets));
        editor.ReplaceAll().ShouldBeTrue();

        for (int i = 0; i < originals.Length; i++)
        {
            var before = originals[i];
            var after = world.Tiles[i + 1, 1];
            after.IsActive.ShouldBeTrue();
            after.Type.ShouldBe(before.Type == gold ? platinum : before.Type);
            after.Wall.ShouldBe(writeWall && before.Type == gold ? (ushort)0 : before.Wall);
            after.WallColor.ShouldBe(before.WallColor);
            after.InvisibleWall.ShouldBe(before.InvisibleWall);
            after.FullBrightWall.ShouldBe(before.FullBrightWall);
            after.TileColor.ShouldBe(before.TileColor);
            after.WireRed.ShouldBe(before.WireRed);
        }
    }
}
