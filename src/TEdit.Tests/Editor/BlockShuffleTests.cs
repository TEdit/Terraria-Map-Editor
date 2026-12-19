using System.Windows.Controls;
using System.Windows.Threading;
using TEdit.Common.IO;
using TEdit.Editor.Plugins;
using TEdit.Editor.Undo;
using TEdit.Geometry;
using TEdit.Terraria;
using TEdit.Terraria.TModLoader;
using TEdit.Tests.Scripting;
using Shouldly;

namespace TEdit.Tests.Editor;

[NotInParallel]
public sealed class BlockShuffleTests
{
    [Test]
    public async Task TileOnlyShuffleSamplesOnceAndKeepsOtherLayersAtTheirPositions()
    {
        var world = TestWorldFactory.CreateSmallWorld();
        const int y = 30;
        for (int x = 29; x <= 34; x++)
        {
            ref var tile = ref world.Tiles[x, y];
            tile.IsActive = x != 32;
            tile.Type = (ushort)(x % 2);
            tile.TileColor = (byte)(x - 28);
            tile.BrickStyle = x == 30 ? BrickStyle.HalfBrick : BrickStyle.Full;
            tile.InvisibleBlock = x == 30;
            tile.FullBrightBlock = x == 32;
            tile.U = (short)(x * 18);
            tile.V = (short)(x * 36);
            tile.Wall = (ushort)(x - 28);
            tile.WallColor = (byte)(34 - x);
            tile.InvisibleWall = x == 32;
            tile.FullBrightWall = x == 30;
            tile.LiquidType = x % 2 == 0 ? LiquidType.Water : LiquidType.Honey;
            tile.LiquidAmount = (byte)(x + 100);
            tile.WireRed = x == 30;
            tile.WireGreen = x == 31;
            tile.WireBlue = x == 32;
            tile.WireYellow = x == 33;
            tile.Actuator = x == 30;
            tile.InActive = x == 30;
        }

        var original = Enumerable.Range(29, 6).ToDictionary(x => x, x => world.Tiles[x, y]);
        var options = new BlockShufflePlugin.TileShuffleOptions(50, true, false, true, true);
        var rng = new SequenceRandom(0, 99, 0, 99, 0);
        (await BlockShufflePlugin.ShuffleTilesOnlyAsync(world, new RectangleInt32(30, y, 4, 1), rng, options, null)).ShouldBeTrue();
        rng.Remaining.ShouldBe(0);

        foreach (int x in new[] { 29, 31, 33, 34 })
            world.Tiles[x, y].ShouldBe(original[x]);

        Foreground(world.Tiles[30, y]).ShouldBe(Foreground(original[32]));
        Foreground(world.Tiles[32, y]).ShouldBe(Foreground(original[30]));
        foreach (int x in new[] { 30, 32 })
            Background(world.Tiles[x, y]).ShouldBe(Background(original[x]));
    }

    [Test]
    public async Task TileOnlyShuffleProtectsSpriteFootprintsSupportsAndEntityPositions()
    {
        var world = TestWorldFactory.CreateSmallWorld();
        world.IsTModLoader = true;
        world.TwldData = new TwldData();
        var modEntity = new TagCompound();
        modEntity.Set("X", (short)38);
        modEntity.Set("Y", (short)30);
        world.TwldData.ModTileEntities.Add(modEntity);
        world.TwldData.ModTileGrid[(39, 30)] = new ModTileData();

        const int y = 30;
        world.Chests.Add(new Chest(31, y));
        world.Signs.Add(new Sign(35, y, "Keep this sign"));
        for (var x = 31; x <= 32; x++)
        for (var row = y; row <= y + 1; row++)
        {
            world.Tiles[x, row] = ActiveTile((int)TileType.Chest, (short)((x - 31) * 18), (short)((row - y) * 18));
            world.Tiles[x, y + 2] = ActiveTile(1);
        }

        world.TileFrameImportant[2] = true;
        world.Tiles[33, y] = ActiveTile(2, 18, 18);
        world.Tiles[34, y] = ActiveTile(80); // Cactus uses connected cells without stored frames.
        world.Tiles[35, y] = ActiveTile(1); // Preserve registered entity locations even if the tile is malformed.
        world.Tiles[36, y] = ActiveTile(1000); // Unknown or virtual mod tile.
        world.Tiles[37, y] = ActiveTile((int)TileType.PlanteraBulb);
        world.Tiles[38, y] = ActiveTile(1);
        world.Tiles[39, y] = ActiveTile(1);

        world.Tiles[30, y] = ActiveTile(1); // Side support.
        world.Tiles[31, y - 1] = ActiveTile(1); // Ceiling support.
        world.Tiles[28, y] = ActiveTile(0);
        world.Tiles[42, y] = ActiveTile(1);
        var original = (Tile[,])world.Tiles.Clone();

        var options = new BlockShufflePlugin.TileShuffleOptions(0, true, true, false, true);
        (await BlockShufflePlugin.ShuffleTilesOnlyAsync(world, new RectangleInt32(28, y - 1, 15, 4), new ZeroRandom(), options, null)).ShouldBeTrue();
        world.Tiles[28, y].ShouldBe(original[42, y]);
        world.Tiles[42, y].ShouldBe(original[28, y]);
        for (var x = 29; x <= 41; x++)
        for (var row = y - 1; row <= y + 2; row++)
            world.Tiles[x, row].ShouldBe(original[x, row]);
        world.Chests.ShouldHaveSingleItem();
        world.Signs.ShouldHaveSingleItem().Text.ShouldBe("Keep this sign");
        world.TwldData.ModTileEntities.ShouldHaveSingleItem().ShouldBeSameAs(modEntity);
    }

    [Test]
    public async Task TileOnlyShuffleCommitsOneUndoFrameAndRestoresTheOriginalCells()
    {
        var world = TestWorldFactory.CreateSmallWorld();
        const int y = 30;
        for (int x = 30; x < 33; x++)
        {
            world.Tiles[x, y] = ActiveTile(x - 30);
            world.Tiles[x, y].Wall = (ushort)(x - 29);
            world.Tiles[x, y].LiquidType = LiquidType.Water;
            world.Tiles[x, y].LiquidAmount = (byte)x;
            world.Tiles[x, y].WireRed = true;
        }

        var original = Enumerable.Range(30, 3).Select(x => world.Tiles[x, y]).ToArray();
        using var undo = new UndoManager(world, new TemporaryUndoStorage(), null, () => { });
        var options = new BlockShufflePlugin.TileShuffleOptions(100, true, false, false, true);
        const string label = "Shuffle Block Locations";
        (await BlockShufflePlugin.ShuffleTilesOnlyAsync(world, new RectangleInt32(30, y, 3, 1), new ZeroRandom(), options, undo, label)).ShouldBeTrue();
        var shuffled = Enumerable.Range(30, 3).Select(x => world.Tiles[x, y]).ToArray();

        undo.CurrentIndex.ShouldBe(1);
        undo.History.ShouldHaveSingleItem().Label.ShouldBe(label);
        shuffled.Select(tile => tile.Type).ShouldBe(new ushort[] { 1, 2, 0 });
        undo.Undo().Count.ShouldBe(3);
        Enumerable.Range(30, 3).Select(x => world.Tiles[x, y]).ShouldBe(original);
        undo.Redo().Count.ShouldBe(3);
        Enumerable.Range(30, 3).Select(x => world.Tiles[x, y]).ShouldBe(shuffled);

        (await BlockShufflePlugin.ShuffleTilesOnlyAsync(world, new RectangleInt32(30, y, 1, 1), new ZeroRandom(), options, undo)).ShouldBeFalse();
        undo.CurrentIndex.ShouldBe(1);
    }

    [Test]
    public async Task TileOnlyOptionIsOffByDefaultAndDisablesUnsafeEntityShuffle()
    {
        await ProductionExecutionTests.Ui.Value.InvokeAsync(async () =>
        {
            var dialog = new BlockShufflePluginView(activeSelection: true);
            try
            {
                var tilesOnly = dialog.FindName("TilesOnlyCheckBox").ShouldBeOfType<CheckBox>();
                var includeEntities = dialog.FindName("IncludeTileEntitiesCheckBox").ShouldBeOfType<CheckBox>();
                var supports = dialog.FindName("SensitivePlatformCheckBox").ShouldBeOfType<CheckBox>();
                tilesOnly.IsChecked.ShouldNotBe(true);
                supports.Content.ShouldBe(TEdit.Properties.Language.plugin_blockshuffle_keep_below_entities);
                includeEntities.IsEnabled.ShouldBeTrue();

                tilesOnly.IsChecked = true;
                await Dispatcher.Yield(DispatcherPriority.DataBind);
                includeEntities.IsEnabled.ShouldBeFalse();
                supports.Content.ShouldBe(TEdit.Properties.Language.plugin_blockshuffle_keep_supports);

                tilesOnly.IsChecked = false;
                await Dispatcher.Yield(DispatcherPriority.DataBind);
                includeEntities.IsEnabled.ShouldBeTrue();
            }
            finally
            {
                dialog.Close();
            }
        }).Task.Unwrap();
    }

    private static Tile ActiveTile(int type, short u = 0, short v = 0) =>
        new() { IsActive = true, Type = (ushort)type, U = u, V = v };

    private static object Foreground(Tile tile) =>
        (tile.IsActive, tile.Type, tile.TileColor, tile.BrickStyle, tile.InvisibleBlock, tile.FullBrightBlock, tile.U, tile.V);

    private static object Background(Tile tile) =>
        (tile.Wall, tile.WallColor, tile.InvisibleWall, tile.FullBrightWall, tile.LiquidType, tile.LiquidAmount,
            tile.WireRed, tile.WireGreen, tile.WireBlue, tile.WireYellow, tile.Actuator, tile.InActive);

    private sealed class SequenceRandom(params int[] values) : Random
    {
        private readonly Queue<int> _values = new(values);
        public int Remaining => _values.Count;

        public override int Next(int maxValue)
        {
            var value = _values.Dequeue();
            value.ShouldBeInRange(0, maxValue - 1);
            return value;
        }
    }

    private sealed class ZeroRandom : Random
    {
        public override int Next(int maxValue) => 0;
    }
}
