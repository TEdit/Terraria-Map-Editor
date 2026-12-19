using System.Linq;
using TEdit.Editor.Clipboard;
using TEdit.Editor.Undo;
using TEdit.Geometry;
using TEdit.Terraria;
using TEdit.Tests.Scripting;
using Shouldly;

namespace TEdit.Tests.Clipboard;

[NotInParallel]
public sealed class ChestPasteUndoRegressionTests
{
    [Test]
    [Arguments(2, 2)]
    [Arguments(3, 2)]
    [Arguments(2, 3)]
    [Arguments(3, 3)]
    public void PasteMultipleChests_PreservesDataAcrossRepeatedUndoRedo(int sourceX, int sourceY)
    {
        var world = TestWorldFactory.CreateSmallWorld();
        PlaceChest(world, 10, 20, "First source", 29, 3);
        PlaceChest(world, 10 + sourceX, 20 + sourceY, "Second source", 73, 50);
        PlaceChest(world, 40, 20, "First destination", 8, 10);
        PlaceChest(world, 42, 22, "Second destination", 9, 20);

        var buffer = ClipboardBuffer.GetSelectionBuffer(world, new RectangleInt32(10, 20, 6, 6));
        using var undo = new UndoManager(world, new TemporaryUndoStorage(), notifyTileChanged: null, undoApplied: () => { });
        buffer.Paste(world, new Vector2Int32(40, 20), undo, new PasteOptions());

        // Grouped tiles can replay the second destination chest's non-anchor
        // before its anchor. Its metadata must survive the next undo as well.
        for (int cycle = 0; cycle < 3; cycle++)
        {
            AssertChest(world, 40, 20, "First source", 29, 3);
            AssertChest(world, 40 + sourceX, 20 + sourceY, "Second source", 73, 50);
            world.Chests.Count.ShouldBe(4);
            undo.Undo();
            AssertChest(world, 40, 20, "First destination", 8, 10);
            AssertChest(world, 42, 22, "Second destination", 9, 20);
            world.Chests.Count.ShouldBe(4);
            undo.Redo();
        }
        AssertChest(world, 10, 20, "First source", 29, 3);
        AssertChest(world, 10 + sourceX, 20 + sourceY, "Second source", 73, 50);
        AssertChest(world, 40, 20, "First source", 29, 3);
        AssertChest(world, 40 + sourceX, 20 + sourceY, "Second source", 73, 50);
        world.Chests.Count.ShouldBe(4);
    }

    [Test]
    public void PasteChestIntoEmptySpace_WhenPasteOverTilesIsDisabled_PreservesDataThroughUndoRedo()
    {
        var world = TestWorldFactory.CreateSmallWorld();
        PlaceChest(world, 10, 20, "Source", itemId: 29, stack: 3);

        var buffer = ClipboardBuffer.GetSelectionBuffer(world, new RectangleInt32(10, 20, 2, 2));
        var undo = new UndoManager(world, new TemporaryUndoStorage(), notifyTileChanged: null, undoApplied: () => { });
        var options = new PasteOptions { PasteOverTiles = false };

        try
        {
            buffer.Paste(world, new Vector2Int32(40, 20), undo, options);

            AssertChest(world, 10, 20, "Source", 29, 3);
            AssertChest(world, 40, 20, "Source", 29, 3);
            world.Chests.Count.ShouldBe(2);

            undo.Undo();

            AssertChest(world, 10, 20, "Source", 29, 3);
            world.GetChestAtTile(40, 20).ShouldBeNull();
            world.Chests.ShouldHaveSingleItem();

            undo.Redo();

            AssertChest(world, 10, 20, "Source", 29, 3);
            AssertChest(world, 40, 20, "Source", 29, 3);
            world.Chests.Count.ShouldBe(2);
        }
        finally
        {
            undo.Dispose();
        }
    }

    [Test]
    public void PasteChestOverChest_PreservesClipboardDataThroughUndoRedo()
    {
        var world = TestWorldFactory.CreateSmallWorld();
        PlaceChest(world, 10, 20, "Source", itemId: 29, stack: 3);
        PlaceChest(world, 40, 20, "Destination", itemId: 73, stack: 50);

        var buffer = ClipboardBuffer.GetSelectionBuffer(world, new RectangleInt32(10, 20, 2, 2));
        var undo = new UndoManager(world, new TemporaryUndoStorage(), notifyTileChanged: null, undoApplied: () => { });

        try
        {
            buffer.Paste(world, new Vector2Int32(40, 20), undo, new PasteOptions());

            AssertChest(world, 10, 20, "Source", 29, 3);
            AssertChest(world, 40, 20, "Source", 29, 3);
            world.Chests.Count.ShouldBe(2);

            undo.Undo();

            AssertChest(world, 10, 20, "Source", 29, 3);
            AssertChest(world, 40, 20, "Destination", 73, 50);
            world.Chests.Count.ShouldBe(2);

            undo.Redo();

            AssertChest(world, 10, 20, "Source", 29, 3);
            AssertChest(world, 40, 20, "Source", 29, 3);
            world.Chests.Count.ShouldBe(2);
        }
        finally
        {
            undo.Dispose();
        }
    }

    private static void PlaceChest(World world, int x, int y, string name, int itemId, int stack)
    {
        var chest = new Chest(x, y, name);
        chest.Items[0].NetId = itemId;
        chest.Items[0].StackSize = stack;
        world.Chests.Add(chest);

        for (int dx = 0; dx < 2; dx++)
        {
            for (int dy = 0; dy < 2; dy++)
            {
                world.Tiles[x + dx, y + dy] = new Tile
                {
                    IsActive = true,
                    Type = (ushort)TileType.Chest,
                    U = (short)(dx * 18),
                    V = (short)(dy * 18),
                };
            }
        }
    }

    private static void AssertChest(
        World world,
        int x,
        int y,
        string name,
        int itemId,
        int stack)
    {
        var matches = world.Chests.Where(c => c.X == x && c.Y == y).ToList();
        var chest = matches.ShouldHaveSingleItem();
        chest.Name.ShouldBe(name);
        chest.Items[0].NetId.ShouldBe(itemId);
        chest.Items[0].StackSize.ShouldBe(stack);
    }
}
