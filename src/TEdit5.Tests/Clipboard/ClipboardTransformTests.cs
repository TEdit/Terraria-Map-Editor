using Avalonia.Headless.XUnit;
using TEdit.Common.IO;
using TEdit.Editor.Clipboard;
using TEdit.Terraria;
using TEdit5.Editor;
using TEdit5.ViewModels;

namespace TEdit5.Tests.Clipboard;

public class ClipboardTransformTests
{
    [AvaloniaFact]
    public void DeleteUndoRestoresDisplayDollAccessoriesDyesAndPrefixOnlyItems()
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
        Assert.Empty(world.TileEntities);
        doc.NavigateHistory(0);
        var restored = Assert.Single(world.TileEntities);
        Assert.Equal(77, restored.Id);
        Assert.Equal("New", restored.Items[0].ModPrefixName);
        Assert.Equal("Dye", restored.Dyes[1].ModItemName);
        Assert.Equal(8, restored.Misc[0].ModItemData.GetInt("marker"));
    }

    [Fact]
    public void OriginalEntityPayloadWithoutDyesOrMiscRemainsReadable()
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
        Assert.True(ModDataSerializer.LoadModPayload(reader, [], [target]));
        Assert.Equal("Original", target.ModName);
        Assert.Empty(target.Dyes);
        Assert.Empty(target.Misc);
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

    [AvaloniaFact]
    public void CancelledMirrorAndRotationLeaveOriginalObjectsAndContentsIntact()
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
        Assert.Equal(22, entity.Id);
        entity.StackSize = 9;
        paste.Cancel();
        doc.StartPaste();
        doc.Paste!.RotateCW();
        var rotated = doc.Paste.Buffer;
        Assert.Empty(rotated.Chests);
        Assert.Empty(rotated.Signs);
        Assert.Empty(rotated.TileEntities);
        doc.Paste.Cancel();

        Assert.Same(source, doc.SelectedSchematic);
        Assert.Equal(3, source.GetChestAtTile(1, 1).Items[0].StackSize);
        Assert.Equal("message", source.GetSignAtTile(5, 1).Text);
        Assert.Equal(2, source.GetTileEntityAtTile(8, 1).StackSize);
        Assert.False(doc.IsModified);
    }

    [AvaloniaFact]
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
        Assert.Empty(world.Chests);
        Assert.Empty(world.Signs);
        Assert.Empty(world.TileEntities);
        doc.NavigateHistory(2);
        VerifyBoth();

        void VerifyBoth()
        {
            Assert.Equal(0, world.GetTileEntityAtTile(12, 11).Id);
            Assert.Equal(1, world.GetTileEntityAtTile(33, 11).Id);
            foreach (var (dresser, sign, frame) in new[] { (18, 15, 12), (26, 30, 33) })
            {
                Assert.Equal((ushort)TileType.Dresser, world.Tiles[dresser, 11].Type);
                Assert.Equal(0, world.Tiles[dresser, 11].U);
                Assert.Equal(3, world.GetChestAtTile(dresser, 11).Items[0].StackSize);
                Assert.Equal("message", world.GetSignAtTile(sign, 11).Text);
                Assert.Equal(2, world.GetTileEntityAtTile(frame, 11).StackSize);
            }
        }
    }

    [AvaloniaFact]
    public void UnknownVirtualTileCanBeTransformedWithoutLosingFrameTable()
    {
        using var doc = Create();
        var source = doc.SelectedSchematic!;
        source.TileFrameImportant = [true, false];
        source.Tiles[0, 0] = new Tile { IsActive = true, Type = ushort.MaxValue };
        var flipped = source.FlipX();
        Assert.Equal(ushort.MaxValue, flipped.Tiles[11, 0].Type);
        var rotated = flipped.Rotate();
        Assert.Equal(ushort.MaxValue, rotated.Tiles[7, 11].Type);
        Assert.Equal(source.TileFrameImportant, rotated.Resize(16, 24).TileFrameImportant);
    }
}
