using System.Collections.ObjectModel;
using System.Linq;
using Shouldly;
using TEdit.Editor.Clipboard;
using TEdit.Geometry;
using TEdit.Terraria;
using TEdit.Tests.Scripting;

namespace TEdit.Tests.Clipboard;

/// <summary>
/// Tests for ghost tile entity / chest / sign cleanup during
/// copy, paste, delete, erase, undo, and redo operations.
/// A "ghost" entry is a chest/sign/tile-entity that remains in the
/// world's collection after its corresponding tile has been removed
/// or overwritten with a non-container tile.
/// </summary>
public class ContainerCleanupTests
{


    #region Paste over container — ghost cleanup

    [Test]
    public void Paste_NonChestOverChestTile_ShouldRemoveChestEntry()
    {
        // Arrange: world with a chest at (10, 40)
        var world = TestWorldFactory.CreateWorldWithChestsAndSigns();
        var chestBefore = world.GetChestAtTile(10, 40);
        chestBefore.ShouldNotBeNull();

        // Create a buffer with a plain dirt tile at the chest position
        var buffer = new ClipboardBuffer(
            new Vector2Int32(1, 1),
            tileFrameImportant: world.TileFrameImportant);
        buffer.Tiles[0, 0] = new Tile { IsActive = true, Type = 0 }; // Dirt

        // Act: paste dirt over the chest location
        buffer.Paste(world, new Vector2Int32(10, 40), undo: null, new PasteOptions());

        // Assert: tile should no longer be a chest
        world.Tiles[10, 40].IsChest().ShouldBeFalse();

        // The chest entry should be removed — a ghost means it persists
        var ghostChest = world.GetChestAtTile(10, 40);
        ghostChest.ShouldBeNull(); // FAILS if ghost entity bug exists
    }

    [Test]
    public void Paste_NonSignOverSignTile_ShouldRemoveSignEntry()
    {
        var world = TestWorldFactory.CreateWorldWithChestsAndSigns();
        var signBefore = world.GetSignAtTile(15, 40);
        signBefore.ShouldNotBeNull();

        var buffer = new ClipboardBuffer(
            new Vector2Int32(1, 1),
            tileFrameImportant: world.TileFrameImportant);
        buffer.Tiles[0, 0] = new Tile { IsActive = true, Type = 0 }; // Dirt

        buffer.Paste(world, new Vector2Int32(15, 40), undo: null, new PasteOptions());

        world.Tiles[15, 40].IsSign().ShouldBeFalse();
        var ghostSign = world.GetSignAtTile(15, 40);
        ghostSign.ShouldBeNull(); // FAILS if ghost entity bug exists
    }

    [Test]
    public void Paste_NonEntityOverTileEntityTile_ShouldRemoveEntityEntry()
    {
        var world = TestWorldFactory.CreateWorldWithTileEntities();
        var entityBefore = world.GetTileEntityAtTile(10, 50);
        entityBefore.ShouldNotBeNull();

        var buffer = new ClipboardBuffer(
            new Vector2Int32(1, 1),
            tileFrameImportant: world.TileFrameImportant);
        buffer.Tiles[0, 0] = new Tile { IsActive = true, Type = 0 };

        buffer.Paste(world, new Vector2Int32(10, 50), undo: null, new PasteOptions());

        world.Tiles[10, 50].IsTileEntity().ShouldBeFalse();
        var ghostEntity = world.GetTileEntityAtTile(10, 50);
        ghostEntity.ShouldBeNull(); // FAILS if ghost entity bug exists
    }

    #endregion

    #region Paste container over existing container — data replacement

    [Test]
    public void Paste_SignOverExistingSign_ShouldReplaceSignData()
    {
        var world = TestWorldFactory.CreateWorldWithChestsAndSigns();
        var originalSign = world.GetSignAtTile(15, 40);
        originalSign.ShouldNotBeNull();
        originalSign.Text.ShouldBe("Hello from TEdit!");

        // Create buffer with a sign at (0,0) that has different text
        var buffer = new ClipboardBuffer(
            new Vector2Int32(1, 1),
            tileFrameImportant: world.TileFrameImportant);
        buffer.Tiles[0, 0] = new Tile
        {
            IsActive = true,
            Type = (ushort)TileType.Sign
        };
        buffer.Signs.Add(new Sign(0, 0, "Replaced text"));

        buffer.Paste(world, new Vector2Int32(15, 40), undo: null, new PasteOptions());

        var updatedSign = world.GetSignAtTile(15, 40);
        updatedSign.ShouldNotBeNull();
        updatedSign.Text.ShouldBe("Replaced text"); // FAILS — old data kept
    }

    [Test]
    public void Paste_TileEntityOverExistingEntity_ShouldReplaceEntityData()
    {
        var world = TestWorldFactory.CreateWorldWithTileEntities();

        // WeaponRack at (20, 50) with NetId=0
        var original = world.GetTileEntityAtTile(20, 50);
        original.ShouldNotBeNull();
        original.NetId.ShouldBe(0);

        // Buffer with weapon rack that has a different NetId
        var buffer = new ClipboardBuffer(
            new Vector2Int32(1, 1),
            tileFrameImportant: world.TileFrameImportant);
        buffer.Tiles[0, 0] = new Tile
        {
            IsActive = true,
            Type = (ushort)TileType.WeaponRack
        };
        buffer.TileEntities.Add(new TileEntity
        {
            Type = (byte)TileEntityType.WeaponRack,
            PosX = 0,
            PosY = 0,
            NetId = 42,
            StackSize = 1,
        });

        buffer.Paste(world, new Vector2Int32(20, 50), undo: null, new PasteOptions());

        var updated = world.GetTileEntityAtTile(20, 50);
        updated.ShouldNotBeNull();
        updated.NetId.ShouldBe(42); // FAILS — old entity data kept
    }

    #endregion

    #region Paste empty tile over container

    [Test]
    public void Paste_EmptyOverChestTile_ShouldRemoveChestEntry()
    {
        var world = TestWorldFactory.CreateWorldWithChestsAndSigns();
        world.GetChestAtTile(10, 40).ShouldNotBeNull();

        var buffer = new ClipboardBuffer(
            new Vector2Int32(1, 1),
            tileFrameImportant: world.TileFrameImportant);
        buffer.Tiles[0, 0] = new Tile(); // empty tile

        buffer.Paste(world, new Vector2Int32(10, 40), undo: null,
            new PasteOptions { PasteEmpty = true });

        world.Tiles[10, 40].IsActive.ShouldBeFalse();
        var ghost = world.GetChestAtTile(10, 40);
        ghost.ShouldBeNull(); // FAILS if ghost entity bug exists
    }

    #endregion

    #region Region-wide paste creates ghosts

    [Test]
    public void Paste_RegionOverMultipleContainers_ShouldRemoveAllGhosts()
    {
        var world = TestWorldFactory.CreateWorldWithChestsAndSigns();

        int initialChestCount = world.Chests.Count;
        int initialSignCount = world.Signs.Count;
        (initialChestCount > 0).ShouldBeTrue();
        (initialSignCount > 0).ShouldBeTrue();

        // Copy a dirt-only region (no containers) that covers the container area
        int regionWidth = 30;
        int regionHeight = 5;
        var buffer = new ClipboardBuffer(
            new Vector2Int32(regionWidth, regionHeight),
            tileFrameImportant: world.TileFrameImportant);
        for (int x = 0; x < regionWidth; x++)
        {
            for (int y = 0; y < regionHeight; y++)
            {
                buffer.Tiles[x, y] = new Tile { IsActive = true, Type = 0 };
            }
        }

        // Paste at (5, 38) — covers chests at (10,40), (20,40) and sign at (15,40)
        buffer.Paste(world, new Vector2Int32(5, 38), undo: null, new PasteOptions());

        // Count remaining containers at the paste region
        var ghostChests = world.Chests.Where(c =>
            c.X >= 5 && c.X < 5 + regionWidth &&
            c.Y >= 38 && c.Y < 38 + regionHeight).ToList();

        var ghostSigns = world.Signs.Where(s =>
            s.X >= 5 && s.X < 5 + regionWidth &&
            s.Y >= 38 && s.Y < 38 + regionHeight).ToList();

        TestContext.Current!.OutputWriter.WriteLine($"Ghost chests: {ghostChests.Count}, Ghost signs: {ghostSigns.Count}");

        ghostChests.ShouldBeEmpty(); // FAILS if ghost entities persist
        ghostSigns.ShouldBeEmpty();
    }

    #endregion

    #region Erase container tiles — ghost cleanup

    [Test]
    public void Erase_ChestTile_ShouldRemoveChestEntry()
    {
        var world = TestWorldFactory.CreateWorldWithChestsAndSigns();
        world.GetChestAtTile(10, 40).ShouldNotBeNull();

        // Simulate erasing: clear the tile then clean up orphaned containers
        world.Tiles[10, 40].IsActive = false;
        world.Tiles[10, 40].Type = 0;
        world.RemoveOrphanedContainerAt(10, 40);

        var ghost = world.GetChestAtTile(10, 40);
        ghost.ShouldBeNull();
    }

    [Test]
    public void Erase_SignTile_ShouldRemoveSignEntry()
    {
        var world = TestWorldFactory.CreateWorldWithChestsAndSigns();
        world.GetSignAtTile(15, 40).ShouldNotBeNull();

        world.Tiles[15, 40].IsActive = false;
        world.Tiles[15, 40].Type = 0;
        world.RemoveOrphanedContainerAt(15, 40);

        var ghost = world.GetSignAtTile(15, 40);
        ghost.ShouldBeNull();
    }

    [Test]
    public void Erase_TileEntityTile_ShouldRemoveEntityEntry()
    {
        var world = TestWorldFactory.CreateWorldWithTileEntities();
        world.GetTileEntityAtTile(20, 50).ShouldNotBeNull(); // WeaponRack

        world.Tiles[20, 50].IsActive = false;
        world.Tiles[20, 50].Type = 0;
        world.RemoveOrphanedContainerAt(20, 50);

        var ghost = world.GetTileEntityAtTile(20, 50);
        ghost.ShouldBeNull();
    }

    #endregion

    #region Multiple entity types — comprehensive coverage

    [Test]
    public void Erase_AllTileEntityTypes_ShouldRemoveAllEntityEntries()
    {
        var world = TestWorldFactory.CreateWorldWithTileEntities();

        // Verify all entities exist
        world.GetTileEntityAtTile(10, 50).ShouldNotBeNull(); // DisplayDoll
        world.GetTileEntityAtTile(20, 50).ShouldNotBeNull(); // WeaponRack
        world.GetTileEntityAtTile(30, 50).ShouldNotBeNull(); // HatRack
        world.GetTileEntityAtTile(40, 50).ShouldNotBeNull(); // ItemFrame
        world.GetTileEntityAtTile(50, 50).ShouldNotBeNull(); // FoodPlatter

        int initialCount = world.TileEntities.Count;
        initialCount.ShouldBe(5);

        // Erase all entity tiles and clean up orphaned containers
        int[] entityXPositions = { 10, 20, 30, 40, 50 };
        foreach (int x in entityXPositions)
        {
            world.Tiles[x, 50].IsActive = false;
            world.Tiles[x, 50].Type = 0;
            world.RemoveOrphanedContainerAt(x, 50);
        }

        // All entity entries should be removed
        foreach (int x in entityXPositions)
        {
            var ghost = world.GetTileEntityAtTile(x, 50);
            ghost.ShouldBeNull();
        }

        world.TileEntities.ShouldBeEmpty();
    }

    #endregion

    #region Copy preserves containers correctly

    [Test]
    public void Copy_Region_CapturesContainersAtAnchorOnly()
    {
        var world = TestWorldFactory.CreateWorldWithChestsAndSigns();

        // Copy region that includes the chest at (10, 40)
        var area = new RectangleInt32(8, 38, 5, 5);
        var buffer = ClipboardBuffer.GetSelectionBuffer(world, area);

        // Buffer should have 1 chest at relative position (2, 2)
        buffer.Chests.ShouldHaveSingleItem();
        buffer.Chests[0].X.ShouldBe(2); // 10 - 8
        buffer.Chests[0].Y.ShouldBe(2); // 40 - 38
    }

    [Test]
    public void Copy_Region_CapturesTileEntities()
    {
        var world = TestWorldFactory.CreateWorldWithTileEntities();

        // Copy region containing WeaponRack at (20, 50)
        var area = new RectangleInt32(18, 48, 5, 5);
        var buffer = ClipboardBuffer.GetSelectionBuffer(world, area);

        buffer.TileEntities.ShouldHaveSingleItem();
        buffer.TileEntities[0].PosX.ShouldBe((short)2); // 20 - 18
        buffer.TileEntities[0].PosY.ShouldBe((short)2); // 50 - 48
    }

    #endregion

    #region Paste then delete source — no duplicate containers

    [Test]
    public void Paste_ThenClearSource_NoDuplicateChests()
    {
        var world = TestWorldFactory.CreateWorldWithChestsAndSigns();
        int initialChestCount = world.Chests.Count;

        // Copy region with chest at (10, 40)
        var area = new RectangleInt32(8, 38, 5, 5);
        var buffer = ClipboardBuffer.GetSelectionBuffer(world, area);
        buffer.Chests.ShouldHaveSingleItem();

        // Paste to new location
        buffer.Paste(world, new Vector2Int32(60, 38), undo: null, new PasteOptions());

        // Should have one more chest (the pasted copy)
        world.Chests.Count.ShouldBe(initialChestCount + 1);

        // Now clear the original chest tile and clean up
        world.Tiles[10, 40].IsActive = false;
        world.Tiles[10, 40].Type = 0;
        world.RemoveOrphanedContainerAt(10, 40);

        var ghost = world.GetChestAtTile(10, 40);
        ghost.ShouldBeNull();
    }

    #endregion
}
