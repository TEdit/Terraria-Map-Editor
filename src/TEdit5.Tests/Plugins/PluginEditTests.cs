using System.IO.Compression;
using System.Numerics;
using Avalonia.Controls;
using TEdit.Editor.Plugins;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit5.Editor;
using TEdit5.Services;
using TEdit5.Services.Plugins;
using TEdit5.ViewModels;
using TEdit5.Views;

namespace TEdit5.Tests.Plugins;

public class PluginEditTests
{
    [Test, TestExecutor<HeadlessExecutor>]
    public async Task MenuRegistersAllPluginsAndHonorsBusyState()
    {
        using var model = new MainWindowViewModel(new DocumentService(), new ToolSelectionViewModel([new ArrowTool()]));
        var window = new MainWindow { DataContext = model };
        var plugins = window.FindControl<Menu>("MainMenu")!.Items.OfType<MenuItem>()
            .Single(item => Equals(item.Header, Language.menu_plugins)).Items.OfType<MenuItem>().ToArray();
#if DEBUG
        await Assert.That(plugins.Length).IsEqualTo(16);
#else
        await Assert.That(plugins.Length).IsEqualTo(15);
#endif
        await Assert.That(plugins.Where(item => item.IsEnabled).ShouldHaveSingleItem().Header).IsEqualTo(Language.plugin_pixelart_menu);
        var doc = Document();
        model.ReplaceDocument(doc);
        foreach (var item in plugins) item.IsEnabled.ShouldBeTrue(item.Header?.ToString());
        using (doc.TryBeginOperation(Language.progress_saving_world))
            foreach (var item in plugins) item.IsEnabled.ShouldBeFalse();
        foreach (var item in plugins) item.IsEnabled.ShouldBeTrue();
    }

    private static DocumentViewModel Document()
    {
        var world = new World(40, 32, nameof(PluginEditTests), 42)
        {
            Version = WorldConfiguration.CompatibleVersion,
            Tiles = new Tile[32, 40]
        };
        var tools = new ToolSelectionViewModel([new ArrowTool()]);
        return new DocumentViewModel(world, tools, tools.TilePicker);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task SandAndSiltSettleInOrderAndUndoAsOneOperation()
    {
        using var doc = Document();
        var tiles = doc.World.Tiles;
        tiles[4, 3] = new Tile { Type = 53, IsActive = true };
        tiles[4, 5] = new Tile { Type = 123, IsActive = true };
        tiles[4, 10] = new Tile { Type = 1, IsActive = true };
        tiles[4, 9].Wall = 3;
        tiles[6, 5] = new Tile { Type = 224, IsActive = true };
        tiles[7, 4].Type = 112;
        int notified = 0;
        doc.TilesChanged += (_, _, _, _) => notified++;
        await PluginEdits.ApplyAsync(doc, Language.plugin_sandsettle_menu, PluginEdits.SettleAsync, default);
        await Assert.That(doc.UndoManager.History).HasSingleItem();
        await Assert.That(doc.IsModified).IsTrue();
        await Assert.That(notified).IsEqualTo(1);
        await Assert.That(tiles[4, 8].Type).IsEqualTo(53);
        await Assert.That(tiles[4, 9].Type).IsEqualTo(123);
        await Assert.That(tiles[4, 9].Wall).IsEqualTo(3);
        await Assert.That(tiles[6, 39].Type).IsEqualTo(224);
        await Assert.That(tiles[7, 39].IsActive).IsFalse();
        doc.NavigateHistory(0);
        await Assert.That(doc.IsModified).IsFalse();
        await Assert.That(tiles[4, 3].IsActive).IsTrue();
        await Assert.That(tiles[4, 8].IsActive).IsFalse();
        doc.NavigateHistory(1);
        await Assert.That(tiles[4, 8].Type).IsEqualTo(53);
    }

    private static void AddChest(World world, int x, int u)
    {
        world.Chests.Add(new Chest(x, 5) { Name = x.ToString() });
        for (int dx = 0; dx < 2; dx++)
        for (int dy = 0; dy < 2; dy++)
            world.Tiles[x + dx, 5 + dy] = new Tile
            {
                Type = (ushort)TileType.Chest, IsActive = true, U = (short)(u + dx * 18), V = (short)(dy * 18)
            };
    }

    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ChestRemovalHonorsLocksAndRestoresMetadata(bool unlockedOnly)
    {
        using var doc = Document();
        AddChest(doc.World, 4, 0);
        AddChest(doc.World, 8, 72);
        await PluginEdits.ApplyAsync(doc, Language.plugin_removeallchests_menu,
            (d, token) => PluginEdits.RemoveChestsAsync(d, unlockedOnly, token), default);
        await Assert.That(doc.World.Tiles[4, 5].IsActive).IsFalse();
        await Assert.That(doc.World.Tiles[9, 6].IsActive).IsEqualTo(unlockedOnly);
        await Assert.That(doc.World.Chests.Count).IsEqualTo(unlockedOnly ? 1 : 0);
        doc.NavigateHistory(0);
        await Assert.That(doc.World.Chests.Count).IsEqualTo(2);
        await Assert.That(doc.World.GetChestAtTile(4, 5)?.Name).IsEqualTo("4");
        await Assert.That(doc.World.GetChestAtTile(8, 5)?.Name).IsEqualTo("8");
        await Assert.That(doc.World.Tiles[4, 5].IsActive).IsTrue();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments(72, 36)]
    [Arguments(144, 108)]
    [Arguments(828, 648)]
    [Arguments(864, 684)]
    [Arguments(900, 720)]
    [Arguments(936, 756)]
    [Arguments(972, 792)]
    public async Task UnlockPreservesBothFrameColumnsAndChestData(int locked, int open)
    {
        using var doc = Document();
        AddChest(doc.World, 5, locked);
        await PluginEdits.ApplyAsync(doc, Language.plugin_unlockallchests_menu, PluginEdits.UnlockAsync, default);
        await Assert.That(doc.World.Tiles[5, 5].U).IsEqualTo(open);
        await Assert.That(doc.World.Tiles[6, 6].U).IsEqualTo(open + 18);
        await Assert.That(doc.World.Chests.ShouldHaveSingleItem().Name).IsEqualTo("5");
        doc.NavigateHistory(0);
        await Assert.That(doc.World.Tiles[5, 5].U).IsEqualTo(locked);
        await Assert.That(doc.World.Chests.ShouldHaveSingleItem().Name).IsEqualTo("5");
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task CleanseRecordsMossGrowthBeforeChangingNeighborTiles()
    {
        using var doc = Document();
        var tiles = doc.World.Tiles;
        tiles[8, 5] = new Tile { Type = 179, IsActive = true };
        tiles[10, 7] = new Tile { Type = 25, IsActive = true };
        await PluginEdits.ApplyAsync(doc, Language.plugin_cleanseworld_menu, PluginEdits.CleanseAsync, default);
        await Assert.That(tiles[10, 7].Type).IsNotEqualTo(25);
        await Assert.That(tiles[8, 6].Type).IsEqualTo(184);
        doc.NavigateHistory(0);
        await Assert.That(tiles[10, 7].Type).IsEqualTo(25);
        await Assert.That(tiles[8, 6].IsActive).IsFalse();
        await Assert.That(tiles[7, 5].IsActive).IsFalse();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task CancellationRestoresThePreviouslySavedState()
    {
        using var doc = Document();
        using var cancel = new CancellationTokenSource();
        await Assert.That(() => PluginEdits.ApplyAsync(doc, Language.plugin_sandsettle_menu,
            (d, _) =>
            {
                d.UndoManager.SaveTile(1, 2);
                d.World.Tiles[1, 2].IsActive = true;
                cancel.Cancel();
                return Task.CompletedTask;
            }, cancel.Token)).Throws<OperationCanceledException>();
        await Assert.That(doc.IsModified).IsFalse();
        await Assert.That(doc.World.Tiles[1, 2].IsActive).IsFalse();
        await Assert.That(doc.UndoManager.History).IsEmpty();
        await Assert.That(doc.UndoManager.RedoCount).IsEqualTo(0);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments(true)]
    [Arguments(false)]
    public async Task CancelledPluginPreservesRedoAndSavedCheckpoint(bool savedAfterEdit)
    {
        using var doc = Document();
        AddChest(doc.World, 4, 0);
        doc.UndoManager.SaveTile(1, 3);
        doc.World.Tiles[1, 3].Wall = 3;
        doc.UndoManager.SaveUndo(Language.history_edit);
        if (savedAfterEdit) doc.MarkSaved("saved.wld");
        var entry = doc.UndoManager.History.ShouldHaveSingleItem();
        doc.NavigateHistory(0);
        using var cancel = new CancellationTokenSource();
        await Assert.That(() => PluginEdits.ApplyAsync(doc,
            Language.plugin_removeallchests_menu, async (d, token) =>
            {
                await PluginEdits.RemoveChestsAsync(d, false, token);
                cancel.Cancel();
            }, cancel.Token)).Throws<OperationCanceledException>();
        await Assert.That(doc.UndoManager.History.ShouldHaveSingleItem()).IsSameReferenceAs(entry);
        await Assert.That(doc.UndoManager.RedoCount).IsEqualTo(1);
        await Assert.That(doc.IsModified).IsEqualTo(savedAfterEdit);
        await Assert.That(doc.World.Chests.ShouldHaveSingleItem().Name).IsEqualTo("4");
        await Assert.That(doc.World.Tiles[5, 6].IsActive).IsTrue();
        doc.NavigateHistory(1);
        await Assert.That(doc.World.Tiles[1, 3].Wall).IsEqualTo(3);
        await Assert.That(doc.IsModified).IsEqualTo(!savedAfterEdit);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task SpriteDebuggerClipsWholeStylesToWorldBounds()
    {
        using var doc = Document();
        await PluginEdits.ApplyAsync(doc, Language.plugin_spritedebugger_menu, PluginEdits.GenerateSpritesAsync, default);
        await Assert.That(doc.World.Tiles.Cast<Tile>()).Contains(t => t.IsActive);
        doc.NavigateHistory(0);
        await Assert.That(doc.World.Tiles.Cast<Tile>()).DoesNotContain(t => t.IsActive);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments(0UL, 38u)]
    [Arguments(777389080577UL, 0u)]
    public async Task PlayerMapUsesTerrariaNameAndHeaderAndDoesNotModifyWorld(ulong generator, uint version)
    {
        using var doc = Document();
        var world = doc.World;
        world.WorldGenVersion = generator;
        if (version != 0) world.Version = version;
        world.FileRevision = 10;
        world.Tiles[0, 0] = new Tile { IsActive = true, Type = 1, TileColor = 3 };
        world.Tiles[1, 0] = new Tile { IsActive = true, Type = ushort.MaxValue, Wall = 1, WallColor = 4 };
        world.Tiles[2, 0] = new Tile { Wall = ushort.MaxValue };
        world.Tiles[3, 0] = new Tile { LiquidAmount = 255, LiquidType = LiquidType.Water };
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            await PlayerMapFile.BuildMapAsync(world, dir.FullName);
            var file = dir.GetFiles().ShouldHaveSingleItem();
            await Assert.That(file.Name).IsEqualTo(generator == 0 ? $"{world.WorldId}.map" : $"{world.WorldGUID}.map");
            using var reader = new BinaryReader(file.OpenRead());
            await Assert.That(reader.ReadUInt32()).IsEqualTo(world.Version);
            await Assert.That((byte)(reader.ReadUInt64() >> 56)).IsEqualTo((byte)FileType.Map);
            await Assert.That(reader.ReadUInt32()).IsEqualTo(11u);
            await Assert.That(world.FileRevision).IsEqualTo(10u);
            reader.ReadUInt64();
            await Assert.That(reader.ReadString()).IsEqualTo(world.Title);
            await Assert.That(reader.ReadInt32()).IsEqualTo(world.WorldId);
            await Assert.That(reader.ReadInt32()).IsEqualTo(world.TilesHigh);
            await Assert.That(reader.ReadInt32()).IsEqualTo(world.TilesWide);
            var data = WorldConfiguration.SaveConfiguration.GetData(world.Version);
            await Assert.That(reader.ReadInt16()).IsEqualTo(data.MaxTileId + 1);
            await Assert.That(reader.ReadInt16()).IsEqualTo(data.MaxWallId + 1);
            reader.ReadBytes(8);
            var masks = reader.ReadBytes((data.MaxTileId + 8) / 8 + (data.MaxWallId + 8) / 8);
            reader.ReadBytes(masks.Sum(b => BitOperations.PopCount(b)));
            using var map = new DeflateStream(reader.BaseStream, CompressionMode.Decompress);
            // Full-bright painted stone, a virtual tile over a painted wall,
            // then an unknown wall and water over background.
            for (int i = 0; i < world.Tiles.Length; i++)
            {
                int flags = map.ReadByte();
                int type = i < 2 || (i == 3 && data.MaxTileId >= 326) ? 1 : 6;
                await Assert.That(flags >> 1 & 7).IsEqualTo(type);
                if (i < 2) await Assert.That(map.ReadByte()).IsEqualTo((i + 3) << 1);
                if (type == 1)
                {
                    await Assert.That(map.ReadByte()).IsNotEqualTo(-1);
                    if ((flags & 16) != 0) await Assert.That(map.ReadByte()).IsNotEqualTo(-1);
                }
                await Assert.That(map.ReadByte()).IsEqualTo(255);
            }
            await Assert.That(map.ReadByte()).IsEqualTo(-1);
            await Assert.That(world.Tiles[1, 0].Type).IsEqualTo(ushort.MaxValue);
        }
        finally { dir.Delete(true); }
    }
}
