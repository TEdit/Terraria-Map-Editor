using Shouldly;
using TEdit.Terraria;
using TEdit.Geometry;
using System.IO;

namespace TEdit.Editor.Clipboard.Tests;

public class ClipboardEntityTests
{
    private const string TestWorldFile = ".\\WorldFiles\\test-entity-world.wld";

    // Known test region with entities: (64,56) to (79,87)
    private static readonly RectangleInt32 TestRegion = new(64, 56, 16, 32);
    private const int PasteOffsetX = 75; // Paste 75 tiles to the right to avoid overlap with original


    /// <summary>
    /// Checks if a .wld file is a valid binary world file (not a Git LFS pointer).
    /// </summary>
    private static bool IsValidWorldFile(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists) return false;
        if (info.Length < 500) return false;

        using var fs = File.OpenRead(path);
        var buf = new byte[8];
        if (fs.Read(buf, 0, 8) < 8) return false;
        var header = System.Text.Encoding.ASCII.GetString(buf);
        return !header.StartsWith("version ");
    }

    [Test]
    public void CopyPaste_ChestWithItems_PreservesContents()
    {
        TEdit.Terraria.Tests.TestWorlds.Require(TestWorldFile);
        if (!IsValidWorldFile(TestWorldFile)) return;

        // Arrange - Load world
        var (world, error) = World.LoadWorld(TestWorldFile);
        error.ShouldBeNull();
        world.ShouldNotBeNull();

        // Find chest in test region
        var chestInfo = FindChestInRegion(world, TestRegion);
        chestInfo.chest.ShouldNotBeNull();

        var (chestX, chestY, originalChest) = chestInfo;
        TestContext.Current!.OutputWriter.WriteLine($"Found chest at ({chestX}, {chestY}) with {originalChest!.Items.Count(i => i.NetId != 0)} items");

        // Act - Copy the test region
        var buffer = ClipboardBuffer.GetSelectionBuffer(world, TestRegion);

        // Verify chest was copied to buffer
        int bufferChestX = chestX - TestRegion.X;
        int bufferChestY = chestY - TestRegion.Y;
        var bufferChest = buffer.GetChestAtTile(bufferChestX, bufferChestY);
        bufferChest.ShouldNotBeNull();
        TestContext.Current!.OutputWriter.WriteLine($"Buffer chest at ({bufferChestX}, {bufferChestY})");

        // Act - Paste 100 tiles to the right
        var pasteAnchor = new Vector2Int32(TestRegion.X + PasteOffsetX, TestRegion.Y);
        buffer.Paste(world, pasteAnchor, undo: null, new PasteOptions());

        // Assert - Find pasted chest at new location
        int pastedChestX = chestX + PasteOffsetX;
        var pastedChest = world.GetChestAtTile(pastedChestX, chestY);
        pastedChest.ShouldNotBeNull();
        TestContext.Current!.OutputWriter.WriteLine($"Pasted chest at ({pastedChest.X}, {pastedChest.Y})");

        // Verify position
        pastedChest.X.ShouldBe(pastedChestX);
        pastedChest.Y.ShouldBe(chestY);

        // Verify items match
        AssertChestItemsEqual(originalChest, pastedChest);
        TestContext.Current!.OutputWriter.WriteLine("All items verified successfully");
    }

    [Test]
    public void CopyPaste_Sign_PreservesText()
    {
        TEdit.Terraria.Tests.TestWorlds.Require(TestWorldFile);
        if (!IsValidWorldFile(TestWorldFile)) return;

        // Arrange
        var (world, error) = World.LoadWorld(TestWorldFile);
        error.ShouldBeNull();
        world.ShouldNotBeNull();

        var signInfo = FindSignInRegion(world, TestRegion);
        signInfo.sign.ShouldNotBeNull();

        var (signX, signY, originalSign) = signInfo;

        // Act - Copy
        var buffer = ClipboardBuffer.GetSelectionBuffer(world, TestRegion);

        // Verify sign was copied to buffer
        int bufferSignX = signX - TestRegion.X;
        int bufferSignY = signY - TestRegion.Y;
        var bufferSign = buffer.GetSignAtTile(bufferSignX, bufferSignY);
        bufferSign.ShouldNotBeNull();

        // Act - Paste
        var pasteAnchor = new Vector2Int32(TestRegion.X + PasteOffsetX, TestRegion.Y);
        buffer.Paste(world, pasteAnchor, undo: null, new PasteOptions());

        // Assert - Find pasted sign
        int pastedSignX = signX + PasteOffsetX;
        var pastedSign = world.GetSignAtTile(pastedSignX, signY);
        pastedSign.ShouldNotBeNull();

        // Verify position and text
        pastedSign.X.ShouldBe(pastedSignX);
        pastedSign.Y.ShouldBe(signY);
        pastedSign.Text.ShouldBe(originalSign!.Text);
    }

    [Test]
    public void CopyPaste_TileEntity_PreservesData()
    {
        TEdit.Terraria.Tests.TestWorlds.Require(TestWorldFile);
        if (!IsValidWorldFile(TestWorldFile)) return;

        // Arrange
        var (world, error) = World.LoadWorld(TestWorldFile);
        error.ShouldBeNull();
        world.ShouldNotBeNull();

        var entityInfo = FindTileEntityInRegion(world, TestRegion);
        entityInfo.entity.ShouldNotBeNull();

        var (entityX, entityY, originalEntity) = entityInfo;

        // Act - Copy
        var buffer = ClipboardBuffer.GetSelectionBuffer(world, TestRegion);

        // Verify entity was copied to buffer
        int bufferEntityX = entityX - TestRegion.X;
        int bufferEntityY = entityY - TestRegion.Y;
        var bufferEntity = buffer.GetTileEntityAtTile(bufferEntityX, bufferEntityY);
        bufferEntity.ShouldNotBeNull();

        // Act - Paste
        var pasteAnchor = new Vector2Int32(TestRegion.X + PasteOffsetX, TestRegion.Y);
        buffer.Paste(world, pasteAnchor, undo: null, new PasteOptions());

        // Assert - Find pasted entity
        int pastedEntityX = entityX + PasteOffsetX;
        var pastedEntity = world.GetTileEntityAtTile(pastedEntityX, entityY);
        pastedEntity.ShouldNotBeNull();

        // Verify position and type
        ((int)pastedEntity.PosX).ShouldBe(pastedEntityX);
        ((int)pastedEntity.PosY).ShouldBe(entityY);
        pastedEntity.Type.ShouldBe(originalEntity!.Type);

        // Verify entity-specific data based on type
        AssertTileEntityDataEqual(originalEntity, pastedEntity);
    }

    #region Helper Methods

    private static (int x, int y, Chest? chest) FindChestInRegion(World world, RectangleInt32 region)
    {
        for (int x = region.X; x < region.Right; x++)
        {
            for (int y = region.Y; y < region.Bottom; y++)
            {
                var tile = world.Tiles[x, y];
                if (tile.IsChest())
                {
                    var anchor = world.GetAnchor(x, y);
                    if (anchor.X == x && anchor.Y == y)
                    {
                        var chest = world.GetChestAtTile(x, y);
                        if (chest != null && chest.Items.Any(i => i.NetId != 0))
                        {
                            return (x, y, chest);
                        }
                    }
                }
            }
        }
        return (0, 0, null);
    }

    private static (int x, int y, Sign? sign) FindSignInRegion(World world, RectangleInt32 region)
    {
        for (int x = region.X; x < region.Right; x++)
        {
            for (int y = region.Y; y < region.Bottom; y++)
            {
                var tile = world.Tiles[x, y];
                if (tile.IsSign())
                {
                    var anchor = world.GetAnchor(x, y);
                    if (anchor.X == x && anchor.Y == y)
                    {
                        var sign = world.GetSignAtTile(x, y);
                        if (sign != null && !string.IsNullOrEmpty(sign.Text))
                        {
                            return (x, y, sign);
                        }
                    }
                }
            }
        }
        return (0, 0, null);
    }

    private static (int x, int y, TileEntity? entity) FindTileEntityInRegion(World world, RectangleInt32 region)
    {
        for (int x = region.X; x < region.Right; x++)
        {
            for (int y = region.Y; y < region.Bottom; y++)
            {
                var tile = world.Tiles[x, y];
                if (tile.IsTileEntity())
                {
                    var anchor = world.GetAnchor(x, y);
                    if (anchor.X == x && anchor.Y == y)
                    {
                        var entity = world.GetTileEntityAtTile(x, y);
                        if (entity != null)
                        {
                            return (x, y, entity);
                        }
                    }
                }
            }
        }
        return (0, 0, null);
    }

    private static void AssertChestItemsEqual(Chest expected, Chest actual)
    {
        actual.Items.Count.ShouldBe(expected.Items.Count);

        for (int i = 0; i < expected.Items.Count; i++)
        {
            actual.Items[i].NetId.ShouldBe(expected.Items[i].NetId);
            actual.Items[i].StackSize.ShouldBe(expected.Items[i].StackSize);
            actual.Items[i].Prefix.ShouldBe(expected.Items[i].Prefix);
        }
    }

    private static void AssertTileEntityDataEqual(TileEntity expected, TileEntity actual)
    {
        // Common properties
        actual.Type.ShouldBe(expected.Type);

        // Type-specific properties
        actual.NetId.ShouldBe(expected.NetId);
        actual.StackSize.ShouldBe(expected.StackSize);
        actual.Prefix.ShouldBe(expected.Prefix);
        actual.Npc.ShouldBe(expected.Npc);

        // Items collection (for DisplayDoll, HatRack, etc.)
        if (expected.Items != null && actual.Items != null)
        {
            actual.Items.Count.ShouldBe(expected.Items.Count);
            for (int i = 0; i < expected.Items.Count; i++)
            {
                actual.Items[i].Id.ShouldBe(expected.Items[i].Id);
                actual.Items[i].StackSize.ShouldBe(expected.Items[i].StackSize);
                actual.Items[i].Prefix.ShouldBe(expected.Items[i].Prefix);
            }
        }

        // Dyes collection
        if (expected.Dyes != null && actual.Dyes != null)
        {
            actual.Dyes.Count.ShouldBe(expected.Dyes.Count);
            for (int i = 0; i < expected.Dyes.Count; i++)
            {
                actual.Dyes[i].Id.ShouldBe(expected.Dyes[i].Id);
                actual.Dyes[i].StackSize.ShouldBe(expected.Dyes[i].StackSize);
                actual.Dyes[i].Prefix.ShouldBe(expected.Dyes[i].Prefix);
            }
        }
    }

    #endregion
}
