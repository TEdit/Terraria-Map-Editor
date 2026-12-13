using System.IO.Compression;
using System.Numerics;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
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
    [AvaloniaFact]
    public void MenuRegistersAllPluginsAndHonorsBusyState()
    {
        using var model = new MainWindowViewModel(new DocumentService(), new ToolSelectionViewModel([new ArrowTool()]));
        var window = new MainWindow { DataContext = model };
        var plugins = window.FindControl<Menu>("MainMenu")!.Items.OfType<MenuItem>()
            .Single(item => Equals(item.Header, Language.menu_plugins)).Items.OfType<MenuItem>().ToArray();
#if DEBUG
        Assert.Equal(16, plugins.Length);
#else
        Assert.Equal(15, plugins.Length);
#endif
        Assert.Equal(Language.plugin_pixelart_menu, Assert.Single(plugins, item => item.IsEnabled).Header);
        var doc = Document();
        model.ReplaceDocument(doc);
        Assert.All(plugins, item => Assert.True(item.IsEnabled, item.Header?.ToString()));
        using (doc.TryBeginOperation(Language.progress_saving_world))
            Assert.All(plugins, item => Assert.False(item.IsEnabled));
        Assert.All(plugins, item => Assert.True(item.IsEnabled));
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

    [AvaloniaFact]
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
        Assert.Single(doc.UndoManager.History);
        Assert.True(doc.IsModified);
        Assert.Equal(1, notified);
        Assert.Equal(53, tiles[4, 8].Type);
        Assert.Equal(123, tiles[4, 9].Type);
        Assert.Equal(3, tiles[4, 9].Wall);
        Assert.Equal(224, tiles[6, 39].Type);
        Assert.False(tiles[7, 39].IsActive);
        doc.NavigateHistory(0);
        Assert.False(doc.IsModified);
        Assert.True(tiles[4, 3].IsActive);
        Assert.False(tiles[4, 8].IsActive);
        doc.NavigateHistory(1);
        Assert.Equal(53, tiles[4, 8].Type);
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

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ChestRemovalHonorsLocksAndRestoresMetadata(bool unlockedOnly)
    {
        using var doc = Document();
        AddChest(doc.World, 4, 0);
        AddChest(doc.World, 8, 72);
        await PluginEdits.ApplyAsync(doc, Language.plugin_removeallchests_menu,
            (d, token) => PluginEdits.RemoveChestsAsync(d, unlockedOnly, token), default);
        Assert.False(doc.World.Tiles[4, 5].IsActive);
        Assert.Equal(unlockedOnly, doc.World.Tiles[9, 6].IsActive);
        Assert.Equal(unlockedOnly ? 1 : 0, doc.World.Chests.Count);
        doc.NavigateHistory(0);
        Assert.Equal(2, doc.World.Chests.Count);
        Assert.Equal("4", doc.World.GetChestAtTile(4, 5)?.Name);
        Assert.Equal("8", doc.World.GetChestAtTile(8, 5)?.Name);
        Assert.True(doc.World.Tiles[4, 5].IsActive);
    }

    [AvaloniaTheory]
    [InlineData(72, 36)]
    [InlineData(144, 108)]
    [InlineData(828, 648)]
    [InlineData(864, 684)]
    [InlineData(900, 720)]
    [InlineData(936, 756)]
    [InlineData(972, 792)]
    public async Task UnlockPreservesBothFrameColumnsAndChestData(int locked, int open)
    {
        using var doc = Document();
        AddChest(doc.World, 5, locked);
        await PluginEdits.ApplyAsync(doc, Language.plugin_unlockallchests_menu, PluginEdits.UnlockAsync, default);
        Assert.Equal(open, doc.World.Tiles[5, 5].U);
        Assert.Equal(open + 18, doc.World.Tiles[6, 6].U);
        Assert.Equal("5", Assert.Single(doc.World.Chests).Name);
        doc.NavigateHistory(0);
        Assert.Equal(locked, doc.World.Tiles[5, 5].U);
        Assert.Equal("5", Assert.Single(doc.World.Chests).Name);
    }

    [AvaloniaFact]
    public async Task CleanseRecordsMossGrowthBeforeChangingNeighborTiles()
    {
        using var doc = Document();
        var tiles = doc.World.Tiles;
        tiles[8, 5] = new Tile { Type = 179, IsActive = true };
        tiles[10, 7] = new Tile { Type = 25, IsActive = true };
        await PluginEdits.ApplyAsync(doc, Language.plugin_cleanseworld_menu, PluginEdits.CleanseAsync, default);
        Assert.NotEqual(25, tiles[10, 7].Type);
        Assert.Equal(184, tiles[8, 6].Type);
        doc.NavigateHistory(0);
        Assert.Equal(25, tiles[10, 7].Type);
        Assert.False(tiles[8, 6].IsActive);
        Assert.False(tiles[7, 5].IsActive);
    }

    [AvaloniaFact]
    public async Task CancellationRestoresThePreviouslySavedState()
    {
        using var doc = Document();
        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PluginEdits.ApplyAsync(doc, Language.plugin_sandsettle_menu,
            (d, _) =>
            {
                d.UndoManager.SaveTile(1, 2);
                d.World.Tiles[1, 2].IsActive = true;
                cancel.Cancel();
                return Task.CompletedTask;
            }, cancel.Token));
        Assert.False(doc.IsModified);
        Assert.False(doc.World.Tiles[1, 2].IsActive);
        Assert.Empty(doc.UndoManager.History);
        Assert.Equal(0, doc.UndoManager.RedoCount);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancelledPluginPreservesRedoAndSavedCheckpoint(bool savedAfterEdit)
    {
        using var doc = Document();
        AddChest(doc.World, 4, 0);
        doc.UndoManager.SaveTile(1, 3);
        doc.World.Tiles[1, 3].Wall = 3;
        doc.UndoManager.SaveUndo(Language.history_edit);
        if (savedAfterEdit) doc.MarkSaved("saved.wld");
        var entry = Assert.Single(doc.UndoManager.History);
        doc.NavigateHistory(0);
        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PluginEdits.ApplyAsync(doc,
            Language.plugin_removeallchests_menu, async (d, token) =>
            {
                await PluginEdits.RemoveChestsAsync(d, false, token);
                cancel.Cancel();
            }, cancel.Token));
        Assert.Same(entry, Assert.Single(doc.UndoManager.History));
        Assert.Equal(1, doc.UndoManager.RedoCount);
        Assert.Equal(savedAfterEdit, doc.IsModified);
        Assert.Equal("4", Assert.Single(doc.World.Chests).Name);
        Assert.True(doc.World.Tiles[5, 6].IsActive);
        doc.NavigateHistory(1);
        Assert.Equal(3, doc.World.Tiles[1, 3].Wall);
        Assert.Equal(!savedAfterEdit, doc.IsModified);
    }

    [AvaloniaFact]
    public async Task SpriteDebuggerClipsWholeStylesToWorldBounds()
    {
        using var doc = Document();
        await PluginEdits.ApplyAsync(doc, Language.plugin_spritedebugger_menu, PluginEdits.GenerateSpritesAsync, default);
        Assert.Contains(doc.World.Tiles.Cast<Tile>(), t => t.IsActive);
        doc.NavigateHistory(0);
        Assert.DoesNotContain(doc.World.Tiles.Cast<Tile>(), t => t.IsActive);
    }

    [AvaloniaTheory]
    [InlineData(0UL, 38u)]
    [InlineData(777389080577UL, 0u)]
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
            var file = Assert.Single(dir.GetFiles());
            Assert.Equal(generator == 0 ? $"{world.WorldId}.map" : $"{world.WorldGUID}.map", file.Name);
            using var reader = new BinaryReader(file.OpenRead());
            Assert.Equal(world.Version, reader.ReadUInt32());
            Assert.Equal((byte)FileType.Map, (byte)(reader.ReadUInt64() >> 56));
            Assert.Equal(11u, reader.ReadUInt32());
            Assert.Equal(10u, world.FileRevision);
            reader.ReadUInt64();
            Assert.Equal(world.Title, reader.ReadString());
            Assert.Equal(world.WorldId, reader.ReadInt32());
            Assert.Equal(world.TilesHigh, reader.ReadInt32());
            Assert.Equal(world.TilesWide, reader.ReadInt32());
            var data = WorldConfiguration.SaveConfiguration.GetData(world.Version);
            Assert.Equal(data.MaxTileId + 1, reader.ReadInt16());
            Assert.Equal(data.MaxWallId + 1, reader.ReadInt16());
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
                Assert.Equal(type, flags >> 1 & 7);
                if (i < 2) Assert.Equal((i + 3) << 1, map.ReadByte());
                if (type == 1)
                {
                    Assert.NotEqual(-1, map.ReadByte());
                    if ((flags & 16) != 0) Assert.NotEqual(-1, map.ReadByte());
                }
                Assert.Equal(255, map.ReadByte());
            }
            Assert.Equal(-1, map.ReadByte());
            Assert.Equal(ushort.MaxValue, world.Tiles[1, 0].Type);
        }
        finally { dir.Delete(true); }
    }
}
