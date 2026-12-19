using System.Collections.ObjectModel;
using System.IO;
using TEdit.Common.IO;
using TEdit.Editor.Clipboard;
using TEdit.Editor.Undo;
using TEdit.Geometry;
using TEdit.Terraria;
using TEdit.Terraria.TModLoader;
using TEdit.Tests.Scripting;
using Shouldly;

namespace TEdit.Tests.Clipboard;

// UndoManager uses a process-wide cache directory and filenames.
[NotInParallel]
public sealed class EntityPasteUndoRegressionTests
{
    public enum EntityKind { Chest, Sign, ItemFrame, DisplayDoll, ModChest, ModItemFrame }

    [Test]
    public void ValidationRepairsMissingEntityDataWithoutRenumberingSparseIds()
    {
        var world = ExecutionWorldFixture.Create(150, 150);
        for (int x = 10; x < 138; x += 4)
        for (int y = 10; y < 138; y += 4)
            world.Tiles[x, y] = new Tile { IsActive = true, Type = (ushort)TileType.LogicSensor };
        world.TileEntities.Add(TileEntity.CreateForTile(world.Tiles[10, 10], 10, 10, 512));
        world.Validate();
        world.TileEntities.Count.ShouldBe(1024);
        world.TileEntities.Select(e => e.Id).Distinct().Count().ShouldBe(1024);
        world.GetTileEntityAtTile(10, 10).Id.ShouldBe(512);
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task PasteUsesWorldLocalEntityIdsAndPreservesThemThroughUndoAndSave(bool modded, bool modItem)
    {
        var world = ExecutionWorldFixture.Create();
        world.IsTModLoader = modded;
        if (modded) world.TwldData = new TwldData();
        var kind = modded ? EntityKind.ModItemFrame : EntityKind.ItemFrame;
        Place(world, kind, 10, 10, 1);
        Place(world, kind, 40, 10, 2);
        world.TileEntities[0].Id = 3;
        if (modItem)
        {
            world.TileEntities[0].ModName = "TestMod";
            world.TileEntities[0].ModItemName = "TestItem";
        }
        if (modded)
        {
            world.TileEntities[0].ModPrefixMod = "TestMod";
            world.TileEntities[0].ModPrefixName = "TestPrefix";
        }
        world.TileEntities[1].Id = 41;
        using var undo = new UndoManager(world, new TemporaryUndoStorage(), null, () => { });
        var buffer = ClipboardBuffer.GetSelectionBuffer(world, new RectangleInt32(10, 10, 2, 2));
        buffer.Paste(world, new Vector2Int32(40, 10), undo, new PasteOptions());
        buffer.Paste(world, new Vector2Int32(50, 10), undo, new PasteOptions());
        VerifyPastes(world);
        undo.Undo();
        undo.Undo();
        world.TileEntities.Count.ShouldBe(2);
        world.GetTileEntityAtTile(40, 10).Id.ShouldBe(41);
        AssertEntity(world, kind, 40, 10, 2);
        undo.Redo();
        undo.Redo();
        VerifyPastes(world);

        // Missing metadata must not get ID 3 just because there are 3 records.
        Place(world, kind, 60, 10, 4);
        world.TileEntities.RemoveAt(world.TileEntities.Count - 1);
        var folder = Directory.CreateTempSubdirectory("tedit-paste-");
        try
        {
            var path = Path.Combine(folder.FullName, "test.wld");
            await World.SaveAsync(world, path);
            var (loaded, error) = World.LoadWorld(path);
            error.ShouldBeNull();
            VerifyPastes(loaded);
            loaded.GetTileEntityAtTile(60, 10).Id.ShouldBe(43);
        }
        finally { folder.Delete(true); }

        void VerifyPastes(World current)
        {
            current.GetTileEntityAtTile(10, 10).Id.ShouldBe(3);
            current.GetTileEntityAtTile(40, 10).Id.ShouldBe(41);
            current.GetTileEntityAtTile(50, 10).Id.ShouldBe(42);
            foreach (int x in new[] { 10, 40, 50 })
            {
                var entity = current.GetTileEntityAtTile(x, 10);
                entity.StackSize.ShouldBe((short)1);
                if (modded)
                {
                    var item = entity.ToItem();
                    if (modItem) item.ModItemName.ShouldBe("TestItem");
                    else item.NetId.ShouldBe(29);
                    item.StackSize.ShouldBe(1);
                    item.ModPrefixName.ShouldBe("TestPrefix");
                    item.ModGlobalData.Single().GetInt("marker").ShouldBe(11);
                    entity.ModItemData.GetInt("marker").ShouldBe(1);
                    entity.ModGlobalData.Single().GetInt("marker").ShouldBe(11);
                }
            }
        }
    }

    public static IEnumerable<(EntityKind Kind, bool Shifted)> PasteCases()
    {
        foreach (var kind in Enum.GetValues<EntityKind>())
        foreach (bool shifted in new[] { false, true })
            yield return (kind, shifted);
    }

    [Test]
    [MethodDataSource(nameof(PasteCases))]
    public void PasteEntities_PreservesOriginalAndPastedDataAcrossRepeatedUndoRedo(EntityKind kind, bool shifted)
    {
        var world = TestWorldFactory.CreateSmallWorld();
        world.IsTModLoader = IsMod(kind);
        int offset = shifted ? 1 : 0;
        Place(world, kind, 10, 10, 1);
        Place(world, kind, 14 + offset, 14 + offset, 2);
        Place(world, kind, 40, 10, 3);
        Place(world, kind, 44, 14, 4);
        var buffer = ClipboardBuffer.GetSelectionBuffer(world, new RectangleInt32(10, 10, 8, 8));
        using var undo = new UndoManager(world, new TemporaryUndoStorage(), null, () => { });
        buffer.Paste(world, new Vector2Int32(40, 10), undo, new PasteOptions());

        for (int cycle = 0; cycle < 3; cycle++)
        {
            CheckPasted();
            undo.Undo();
            AssertEntity(world, kind, 40, 10, 3);
            AssertEntity(world, kind, 44, 14, 4);
            CheckSources();
            undo.Redo();
        }
        CheckPasted();

        void CheckSources()
        {
            AssertEntity(world, kind, 10, 10, 1);
            AssertEntity(world, kind, 14 + offset, 14 + offset, 2);
            EntityCount(world, kind).ShouldBe(4);
        }
        void CheckPasted()
        {
            AssertEntity(world, kind, 40, 10, 1);
            AssertEntity(world, kind, 44 + offset, 14 + offset, 2);
            CheckSources();
        }
    }

    [Test]
    [Arguments(EntityKind.Chest)]
    [Arguments(EntityKind.Sign)]
    [Arguments(EntityKind.ItemFrame)]
    [Arguments(EntityKind.DisplayDoll)]
    [Arguments(EntityKind.ModChest)]
    [Arguments(EntityKind.ModItemFrame)]
    public void PasteNextToEntity_DoesNotChangeNeighborOutsideSelection(EntityKind kind)
    {
        var world = TestWorldFactory.CreateSmallWorld();
        world.IsTModLoader = IsMod(kind);
        Place(world, kind, 10, 10, 1);
        Place(world, kind, 38, 10, 2);
        Place(world, kind, 40, 10, 3);
        int height = Height(kind);
        var buffer = ClipboardBuffer.GetSelectionBuffer(world, new RectangleInt32(10, 10, 2, height));
        using var undo = new UndoManager(world, new TemporaryUndoStorage(), null, () => { });
        buffer.Paste(world, new Vector2Int32(40, 10), undo, new PasteOptions());
        for (int cycle = 0; cycle < 3; cycle++)
        {
            Check(1);
            undo.Undo();
            Check(3);
            undo.Redo();
        }
        Check(1);

        void Check(int expected)
        {
            AssertEntity(world, kind, 40, 10, expected);
            AssertEntity(world, kind, 38, 10, 2);
            AssertEntity(world, kind, 10, 10, 1);
            EntityCount(world, kind).ShouldBe(3);
        }
    }

    [Test]
    [Arguments(EntityKind.ModChest, false, 0)]
    [Arguments(EntityKind.ModChest, true, 0)]
    [Arguments(EntityKind.ModChest, true, 1)]
    [Arguments(EntityKind.ModItemFrame, false, 0)]
    [Arguments(EntityKind.ModItemFrame, true, 0)]
    [Arguments(EntityKind.ModItemFrame, true, 1)]
    public void EraseVirtualModEntity_PreservesTileIdentityAndPayloadAcrossUndoRedo(
        EntityKind kind, bool hasNeighbor, int entityOffset)
    {
        var world = TestWorldFactory.CreateSmallWorld();
        world.IsTModLoader = true;
        Place(world, kind, 40, 10, 1);
        // Mod entity coordinates need not be the sprite's top-left corner.
        if (IsChest(kind))
        {
            world.Chests[0].X += entityOffset;
            world.Chests[0].Y += entityOffset;
        }
        else
        {
            world.TileEntities[0].PosX += (short)entityOffset;
            world.TileEntities[0].PosY += (short)entityOffset;
        }
        if (hasNeighbor)
            Place(world, kind, 38, 10, 2);
        ushort virtualType = (ushort)(WorldConfiguration.TileCount + 10);
        for (int x = hasNeighbor ? 38 : 40; x < 42; x++)
        for (int y = 10; y < 12; y++)
            world.Tiles[x, y].Type = virtualType;
        using var undo = new UndoManager(world, new TemporaryUndoStorage(), null, () => { });
        for (int x = 40; x < 42; x++)
        for (int y = 10; y < 12; y++)
        {
            undo.SaveTile(x, y, removeEntities: true);
            world.Tiles[x, y] = new Tile();
        }
        undo.SaveUndo();
        for (int cycle = 0; cycle < 3; cycle++)
        {
            EntityCount(world, kind).ShouldBe(hasNeighbor ? 1 : 0);
            if (hasNeighbor)
                AssertEntity(world, kind, 38, 10, 2, virtualType);
            undo.Undo();
            AssertEntity(world, kind, 40, 10, 1, virtualType, entityOffset);
            EntityCount(world, kind).ShouldBe(hasNeighbor ? 2 : 1);
            if (hasNeighbor)
                AssertEntity(world, kind, 38, 10, 2, virtualType);
            undo.Redo();
            for (int x = 40; x < 42; x++)
            for (int y = 10; y < 12; y++)
                world.Tiles[x, y].IsActive.ShouldBeFalse();
        }
        EntityCount(world, kind).ShouldBe(hasNeighbor ? 1 : 0);
        if (hasNeighbor)
            AssertEntity(world, kind, 38, 10, 2, virtualType);
    }

    private static bool IsMod(EntityKind kind) => kind is EntityKind.ModChest or EntityKind.ModItemFrame;
    private static bool IsChest(EntityKind kind) => kind is EntityKind.Chest or EntityKind.ModChest;
    private static int Height(EntityKind kind) => kind == EntityKind.DisplayDoll ? 3 : 2;
    private static ushort TileId(EntityKind kind) => (ushort)(kind switch
    {
        EntityKind.Chest or EntityKind.ModChest => TileType.Chest,
        EntityKind.Sign => TileType.Sign,
        EntityKind.DisplayDoll => TileType.DisplayDoll,
        _ => TileType.ItemFrame,
    });
    private static int EntityCount(World world, EntityKind kind) => IsChest(kind) ? world.Chests.Count
        : kind == EntityKind.Sign ? world.Signs.Count : world.TileEntities.Count;

    private static TagCompound Payload(int value)
    {
        var data = new TagCompound();
        data.Set("marker", value);
        return data;
    }

    private static void Place(World world, EntityKind kind, int x, int y, int value)
    {
        for (int dx = 0; dx < 2; dx++)
        for (int dy = 0; dy < Height(kind); dy++)
            world.Tiles[x + dx, y + dy] = new Tile
            {
                IsActive = true, Type = TileId(kind), U = (short)(dx * 18), V = (short)(dy * 18),
            };
        if (IsChest(kind))
        {
            var chest = new Chest(x, y, $"Chest {value}");
            foreach (int slot in new[] { 0, 39 })
            {
                chest.Items[slot].NetId = 29;
                chest.Items[slot].StackSize = value + slot;
                chest.Items[slot].Prefix = (byte)value;
            }
            if (IsMod(kind))
            {
                chest.Items[0].ModName = "TestMod";
                chest.Items[0].ModItemName = "TestItem";
                chest.Items[0].ModItemData = Payload(value);
                chest.Items[0].ModGlobalData = new() { Payload(value + 10) };
            }
            world.Chests.Add(chest);
        }
        else if (kind == EntityKind.Sign)
            world.Signs.Add(new Sign(x, y, $"Sign {value}\nSecond line"));
        else
        {
            var entity = new TileEntity
            {
                Type = (byte)(kind == EntityKind.DisplayDoll ? TileEntityType.DisplayDoll : TileEntityType.ItemFrame),
                Id = world.TileEntities.Count, PosX = (short)x, PosY = (short)y,
                NetId = 29, StackSize = (short)value, Prefix = (byte)value,
            };
            if (kind == EntityKind.DisplayDoll)
            {
                entity.Items = new ObservableCollection<TileEntityItem>(Enumerable.Range(0, 8)
                    .Select(i => new TileEntityItem { Id = 29, StackSize = (short)(value + i), Prefix = (byte)value }));
                entity.Dyes = new ObservableCollection<TileEntityItem>(Enumerable.Range(0, 8)
                    .Select(i => new TileEntityItem { Id = 1007, StackSize = (short)(value + i), Prefix = (byte)value }));
            }
            if (kind == EntityKind.DisplayDoll)
            {
                // Version 279 saves eight slots; loading pads the newer ninth slot.
                entity.Items.Add(new TileEntityItem());
                entity.Dyes.Add(new TileEntityItem());
            }
            if (IsMod(kind))
            {
                entity.ModItemData = Payload(value);
                entity.ModGlobalData = new() { Payload(value + 10) };
            }
            world.TileEntities.Add(entity);
        }
    }

    private static void AssertEntity(World world, EntityKind kind, int x, int y, int value,
        ushort? tileType = null, int entityOffset = 0)
    {
        for (int dx = 0; dx < 2; dx++)
        for (int dy = 0; dy < Height(kind); dy++)
        {
            var tile = world.Tiles[x + dx, y + dy];
            tile.IsActive.ShouldBeTrue();
            tile.Type.ShouldBe(tileType ?? TileId(kind));
            tile.U.ShouldBe((short)(dx * 18));
            tile.V.ShouldBe((short)(dy * 18));
        }
        x += entityOffset;
        y += entityOffset;
        if (IsChest(kind))
        {
            var chest = world.Chests.Where(c => c.X == x && c.Y == y).ShouldHaveSingleItem();
            chest.Name.ShouldBe($"Chest {value}");
            foreach (int slot in new[] { 0, 39 })
            {
                chest.Items[slot].NetId.ShouldBe(29);
                chest.Items[slot].StackSize.ShouldBe(value + slot);
                chest.Items[slot].Prefix.ShouldBe((byte)value);
            }
            if (IsMod(kind))
            {
                chest.Items[0].ModName.ShouldBe("TestMod");
                chest.Items[0].ModItemName.ShouldBe("TestItem");
                chest.Items[0].ModItemData.GetInt("marker").ShouldBe(value);
                chest.Items[0].ModGlobalData.ShouldHaveSingleItem().GetInt("marker").ShouldBe(value + 10);
            }
        }
        else if (kind == EntityKind.Sign)
            world.Signs.Where(s => s.X == x && s.Y == y).ShouldHaveSingleItem().Text.ShouldBe($"Sign {value}\nSecond line");
        else
        {
            var entity = world.TileEntities.Where(e => e.PosX == x && e.PosY == y).ShouldHaveSingleItem();
            entity.Type.ShouldBe((byte)(kind == EntityKind.DisplayDoll ? TileEntityType.DisplayDoll : TileEntityType.ItemFrame));
            if (kind == EntityKind.DisplayDoll)
            {
                entity.Items.Count.ShouldBe(9);
                entity.Dyes.Count.ShouldBe(9);
                for (int i = 0; i < 8; i++)
                {
                    entity.Items[i].Id.ShouldBe((short)29);
                    entity.Dyes[i].Id.ShouldBe((short)1007);
                    ((int)entity.Items[i].StackSize).ShouldBe(value + i);
                    ((int)entity.Dyes[i].StackSize).ShouldBe(value + i);
                    entity.Items[i].Prefix.ShouldBe((byte)value);
                    entity.Dyes[i].Prefix.ShouldBe((byte)value);
                }
            }
            else
            {
                entity.NetId.ShouldBe(29);
                ((int)entity.StackSize).ShouldBe(value);
                entity.Prefix.ShouldBe((byte)value);
            }
            if (IsMod(kind))
            {
                entity.ModItemData.GetInt("marker").ShouldBe(value);
                entity.ModGlobalData.ShouldHaveSingleItem().GetInt("marker").ShouldBe(value + 10);
            }
        }
    }
}
