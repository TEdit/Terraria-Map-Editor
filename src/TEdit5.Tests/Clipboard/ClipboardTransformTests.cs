using TEdit.Common.IO;
using TEdit.Editor.Clipboard;
using TEdit.Terraria;
using TEdit5.Editor;
using TEdit5.ViewModels;

namespace TEdit5.Tests.Clipboard;

public class ClipboardTransformTests
{
    [Test, TestExecutor<HeadlessExecutor>]
    public async Task DeleteUndoRestoresDisplayDollAccessoriesDyesAndPrefixOnlyItems()
    {
        using var doc = Create();
        var world = doc.World;
        world.IsTModLoader = true;
        for (int x = 10; x < 12; x++)
        for (int y = 10; y < 13; y++)
            world.Tiles[x, y] = new Tile
            {
                IsActive = true, Type = (ushort)TileType.DisplayDoll,
                U = (short)((x - 10) * 18), V = (short)((y - 10) * 18)
            };
        var doll = TileEntity.CreateForTile(world.Tiles[10, 10], 10, 10, 77);
        doll.Items[0] = new TileEntityItem { Id = 29, StackSize = 1, ModPrefixMod = "Test", ModPrefixName = "New" };
        doll.Dyes[1] = new TileEntityItem { Id = 1007, StackSize = 1, ModName = "Test", ModItemName = "Dye" };
        doll.Misc[0] = new TileEntityItem { Id = 29, StackSize = 1, ModItemData = new() };
        doll.Misc[0].ModItemData.Set("marker", 8);
        world.TileEntities.Add(doll);
        doc.Selection.SetRectangle(new(10, 10), new(11, 12));
        doc.DeleteSelection("Delete");
        await Assert.That(world.TileEntities).IsEmpty();
        doc.NavigateHistory(0);
        var restored = world.TileEntities.ShouldHaveSingleItem();
        await Assert.That(restored.Id).IsEqualTo(77);
        await Assert.That(restored.Items[0].ModPrefixName).IsEqualTo("New");
        await Assert.That(restored.Dyes[1].ModItemName).IsEqualTo("Dye");
        await Assert.That(restored.Misc[0].ModItemData.GetInt("marker")).IsEqualTo(8);
    }

    [Test]
    public async Task OriginalEntityPayloadWithoutDyesOrMiscRemainsReadable()
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(ModDataSerializer.Magic);
        writer.Write(1);
        var entry = new TagCompound();
        entry.Set("idx", 0);
        entry.Set("mn", "Original");
        var payload = new TagCompound();
        payload.Set("entityMods", new List<TagCompound> { entry });
        TagIO.ToStream(payload, stream, compressed: false);
        stream.Position = 0;
        using var reader = new BinaryReader(stream);
        var target = new TileEntity();
        await Assert.That(ModDataSerializer.LoadModPayload(reader, [], [target])).IsTrue();
        await Assert.That(target.ModName).IsEqualTo("Original");
        await Assert.That(target.Dyes).IsEmpty();
        await Assert.That(target.Misc).IsEmpty();
    }

    private static DocumentViewModel Create()
    {
        var tools = new ToolSelectionViewModel([new ArrowTool()]);
        var world = new World(40, 50, nameof(ClipboardTransformTests))
        {
            Tiles = new Tile[50, 40], Version = WorldConfiguration.CompatibleVersion
        };
        var buffer = new ClipboardBuffer(new(12, 8));
        void Place(TileType type, int x, int width)
        {
            for (int dx = 0; dx < width; dx++)
            for (int dy = 0; dy < 2; dy++)
                buffer.Tiles[x + dx, 1 + dy] = new Tile
                {
                    Type = (ushort)type, IsActive = true, U = (short)(dx * 18), V = (short)(dy * 18)
                };
        }

        Place(TileType.Dresser, 1, 3);
        Place(TileType.Sign, 5, 2);
        Place(TileType.ItemFrame, 8, 2);
        var chest = new Chest(1, 1, "dresser");
        chest.Items[0].NetId = 29;
        chest.Items[0].StackSize = 3;
        buffer.Chests.Add(chest);
        buffer.Signs.Add(new Sign(5, 1, "message"));
        buffer.TileEntities.Add(new TileEntity
        {
            Type = (byte)TileEntityType.ItemFrame, Id = 22, PosX = 8, PosY = 1, NetId = 29, StackSize = 2
        });
        return new DocumentViewModel(world, tools, tools.TilePicker) { SelectedSchematic = buffer };
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task CancelledMirrorAndRotationLeaveOriginalObjectsAndContentsIntact()
    {
        using var doc = Create();
        var source = doc.SelectedSchematic!;
        doc.StartPaste();
        var paste = doc.Paste!;
        paste.FlipH();
        paste.FlipV();
        var flip = paste.Buffer;
        flip.GetChestAtTile(8, 5).Items[0].StackSize = 10;
        flip.GetSignAtTile(5, 5).Text = "changed";
        var entity = flip.GetTileEntityAtTile(2, 5);
        await Assert.That(entity.Id).IsEqualTo(22);
        entity.StackSize = 9;
        paste.Cancel();
        doc.StartPaste();
        doc.Paste!.RotateCW();
        var rotated = doc.Paste.Buffer;
        await Assert.That(rotated.Chests).IsEmpty();
        await Assert.That(rotated.Signs).IsEmpty();
        await Assert.That(rotated.TileEntities).IsEmpty();
        doc.Paste.Cancel();

        await Assert.That(doc.SelectedSchematic).IsSameReferenceAs(source);
        await Assert.That(source.GetChestAtTile(1, 1).Items[0].StackSize).IsEqualTo(3);
        await Assert.That(source.GetSignAtTile(5, 1).Text).IsEqualTo("message");
        await Assert.That(source.GetTileEntityAtTile(8, 1).StackSize).IsEqualTo(2);
        await Assert.That(doc.IsModified).IsFalse();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task MirroredAndOriginalPastesKeepDistinctObjectsThroughUndoAndRedo()
    {
        using var doc = Create();
        var world = doc.World;
        doc.StartPaste();
        var paste = doc.Paste!;
        paste.X = 10;
        paste.Y = 10;
        paste.FlipH();
        await paste.AcceptAsync();
        doc.StartPaste();
        doc.Paste!.X = 25;
        doc.Paste.Y = 10;
        await doc.Paste.AcceptAsync();
        VerifyBoth();
        doc.NavigateHistory(0);
        await Assert.That(world.Chests).IsEmpty();
        await Assert.That(world.Signs).IsEmpty();
        await Assert.That(world.TileEntities).IsEmpty();
        doc.NavigateHistory(2);
        VerifyBoth();

        void VerifyBoth()
        {
            world.GetTileEntityAtTile(12, 11).Id.ShouldBe(0);
            world.GetTileEntityAtTile(33, 11).Id.ShouldBe(1);
            foreach (var (dresser, sign, frame) in new[] { (18, 15, 12), (26, 30, 33) })
            {
                world.Tiles[dresser, 11].Type.ShouldBe((ushort)TileType.Dresser);
                world.Tiles[dresser, 11].U.ShouldBe((short)0);
                world.GetChestAtTile(dresser, 11).Items[0].StackSize.ShouldBe(3);
                world.GetSignAtTile(sign, 11).Text.ShouldBe("message");
                world.GetTileEntityAtTile(frame, 11).StackSize.ShouldBe((short)2);
            }
        }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task UnknownVirtualTileCanBeTransformedWithoutLosingFrameTable()
    {
        using var doc = Create();
        var source = doc.SelectedSchematic!;
        source.TileFrameImportant = [true, false];
        source.Tiles[0, 0] = new Tile { IsActive = true, Type = ushort.MaxValue };
        var flipped = source.FlipX();
        await Assert.That(flipped.Tiles[11, 0].Type).IsEqualTo(ushort.MaxValue);
        var rotated = flipped.Rotate();
        await Assert.That(rotated.Tiles[7, 11].Type).IsEqualTo(ushort.MaxValue);
        await Assert.That(rotated.Resize(16, 24).TileFrameImportant).IsEqualTo(source.TileFrameImportant);
    }
}
