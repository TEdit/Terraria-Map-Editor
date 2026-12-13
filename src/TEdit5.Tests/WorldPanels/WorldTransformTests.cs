using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using TEdit.Editor;
using TEdit.Geometry;
using TEdit.Terraria;
using TEdit5.ViewModels;
using TEdit5.ViewModels.WorldPanels;
using TEdit5.Views.WorldPanels;

namespace TEdit5.Tests.WorldPanels;

public class WorldTransformTests
{
    private static World CreateWorld()
    {
        var world = new World(100, 200, "Source")
        {
            Version = WorldConfiguration.CompatibleVersion,
            FileRevision = 12,
            Tiles = new Tile[200, 100],
            SpawnX = 40, SpawnY = 25,
            DungeonX = 190, DungeonY = 20,
            GroundLevel = 35, RockLevel = 60,
            TeamBasedSpawnsSeed = true,
            TreeX2 = 180, TreeX1 = 100, TreeX0 = 50
        };
        world.Tiles[31, 15] = new Tile { IsActive = true, Type = 1, WireBlue = true };
        world.Tiles[199, 99] = new Tile { IsActive = true, Type = 2 };
        world.Chests.Add(new Chest(40, 29, "In"));
        world.Chests.Add(new Chest(130, 30, "Out"));
        world.Signs.Add(new Sign(50, 18, "Sign"));
        world.TileEntities.Add(new TileEntity { PosX = 32, PosY = 20, Id = 45 });
        world.PlayerRooms.Add(new TownManager { Home = new Vector2Int32(35, 16), NpcId = 22 });
        world.PressurePlates.Add(new PressurePlate { PosX = 50, PosY = 50 });
        world.NPCs.Add(new NPC
        {
            SpriteId = 22, Name = "Guide", DisplayName = "Alex", Home = new Vector2Int32Observable(35, 16),
            Position = new Vector2FloatObservable(35 * 16 + 2, 16 * 16 + 5)
        });
        world.Mobs.Add(new NPC { Position = new Vector2FloatObservable(160 * 16, 45 * 16) });
        world.Bestiary.NPCKills["Zombie"] = 15;
        world.CreativePowers.SetPowerStateSafe(CreativePowerId.time_setfrozen, isEnabled: true);
        return world;
    }

    [Fact]
    public void ExpandCentersOddDifferencesAndCopiesWithoutValidationOrSharedState()
    {
        var source = CreateWorld();
        var copy = WorldTransform.Expand(source, 251, 121);
        Assert.Equal(new Vector2Int32(251, 121), copy.Size);
        Assert.Equal(251 * 16, copy.RightWorld);
        Assert.Equal(121 * 16, copy.BottomWorld);
        Assert.True(copy.Tiles[24, 10].IsEmpty);
        Assert.Equal(source.Tiles[31, 15], copy.Tiles[56, 25]);
        Assert.Equal(source.Tiles[199, 99], copy.Tiles[224, 109]);
        Assert.True(copy.Tiles[225, 110].IsEmpty);
        Assert.Equal(65, copy.SpawnX);
        Assert.Equal(35, copy.SpawnY);
        Assert.Equal(65, copy.TeamSpawns[0].X);
        Assert.Equal(45, copy.GroundLevel);
        Assert.Equal(70, copy.RockLevel);
        Assert.Equal(75, copy.TreeX0);
        Assert.Equal(215, copy.DungeonX);
        Assert.Equal(60 * 16 + 2, copy.NPCs[0].Position.X);
        Assert.Equal(26, copy.NPCs[0].Home.Y);
        Assert.Equal(source.WorldGUID, copy.WorldGUID);
        Assert.Equal(source.FileRevision, copy.FileRevision);
        Assert.True(copy.CreativePowers.GetPowerBool(CreativePowerId.time_setfrozen));

        copy.NPCs[0].Home.X = 0;
        copy.Tiles[56, 25] = default;
        copy.Chests[0].Items[0].NetId = 2;
        copy.Bestiary.NPCKills.Clear();
        Assert.True(source.Tiles[31, 15].WireBlue);
        Assert.Equal(35, source.NPCs[0].Home.X);
        Assert.Equal(0, source.Chests[0].Items[0].NetId);
        Assert.Equal(15, source.Bestiary.NPCKills["Zombie"]);
        Assert.Equal(12u, source.FileRevision);
    }

    [Theory]
    [InlineData(true, 41, 83)]
    [InlineData(false, 0, 0)]
    public void CropKeepsOnlySelectedObjectsAndRepositionsThem(bool borders, int margin, int extra)
    {
        var source = CreateWorld();
        var copy = WorldTransform.Crop(source, new RectangleInt32(30, 10, 100, 70), borders);
        Assert.Equal(new Vector2Int32(100 + extra, 70 + extra), copy.Size);
        Assert.Equal(source.Tiles[31, 15], copy.Tiles[margin + 1, margin + 5]);
        Assert.Equal(margin + 10, copy.SpawnX);
        Assert.Equal(margin + 15, copy.SpawnY);
        Assert.Equal(copy.TilesWide / 2, copy.DungeonX);
        Assert.Equal(margin + 10, Assert.Single(copy.Chests).X);
        Assert.Equal(margin + 8, Assert.Single(copy.Signs).Y);
        Assert.Equal(margin + 20, Assert.Single(copy.PressurePlates).PosX);
        Assert.Equal(margin + 5, Assert.Single(copy.PlayerRooms).Home.X);
        Assert.Equal(margin + 2, Assert.Single(copy.TileEntities).PosX);
        Assert.Equal(45, copy.TileEntities[0].Id);
        Assert.Empty(copy.Mobs);
        Assert.Equal(2, source.Chests.Count);
        Assert.Single(source.Mobs);
        Assert.Equal(40, source.Chests[0].X);
        Assert.Equal(40, source.TeamSpawns[0].X);
        Assert.Equal(12u, source.FileRevision);
    }

    [Fact]
    public void ExpandedWorldCanBeSerializedAndOpenedInMemory()
    {
        var source = CreateWorld();
        var expanded = WorldTransform.Expand(source, 300, 200);
        using var memory = new MemoryStream();
        using var writer = new BinaryWriter(memory);
        World.SaveV2(expanded, writer);
        using var reader = new BinaryReader(memory);
        var loaded = new World { Version = expanded.Version };
        World.LoadV2(reader, loaded);
        Assert.Equal(expanded.Size, loaded.Size);
        Assert.Equal(expanded.WorldGUID, loaded.WorldGUID);
        Assert.True(loaded.Tiles[81, 65].WireBlue);
        Assert.Equal(2, source.Chests.Count);
        Assert.Equal(12u, source.FileRevision);
    }

    [Fact]
    public void InvalidDimensionsAndUnsupportedFilesNeverAlterSource()
    {
        var world = CreateWorld();
        Assert.Throws<ArgumentOutOfRangeException>(() => WorldTransform.Expand(world, 199, 100));
        Assert.Throws<ArgumentOutOfRangeException>(() => WorldTransform.Crop(world, new RectangleInt32(100, 0, 101, 80), false));
        world.IsTModLoader = true;
        Assert.Throws<NotSupportedException>(() => WorldTransform.Expand(world, 250, 150));
        Assert.Equal(12u, world.FileRevision);
        Assert.Equal(new Vector2Int32(200, 100), world.Size);
    }

    [AvaloniaFact]
    public async Task ConfirmedDialogsReturnDetachedWorldsAndLeaveSourceClean()
    {
        var tools = new ToolSelectionViewModel([]);
        using var document = new DocumentViewModel(CreateWorld(), tools, tools.TilePicker);
        var owner = new Window();
        owner.Show();
        try
        {
            document.Selection.SetRectangle(new Vector2Int32(30, 10), new Vector2Int32(129, 79));
            var crop = ExpandWorldDialog.CropAsync(owner, document);
            Assert.Single(owner.OwnedWindows).Close(0);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            Assert.Single(owner.OwnedWindows).Close(0);
            var cropped = Assert.IsType<World>(await crop);
            Assert.Equal(new Vector2Int32(183, 153), cropped.Size);
            Assert.Null(document.Operation);
            var expand = ExpandWorldDialog.ShowAsync(owner, document);
            var dialog = Assert.IsType<ExpandWorldDialog>(Assert.Single(owner.OwnedWindows));
            var model = Assert.IsType<ExpandWorldViewModel>(dialog.DataContext);
            model.NewHeight = 150;
            dialog.Close(true);
            var expanded = Assert.IsType<World>(await expand);
            Assert.Equal(new Vector2Int32(200, 150), expanded.Size);
            Assert.Equal(new Vector2Int32(200, 100), document.World.Size);
            Assert.True(document.Selection.IsActive);
            Assert.Null(document.Operation);
            Assert.False(document.IsModified);
        }
        finally { owner.Close(); }
    }

    [AvaloniaFact]
    public async Task DialogCancellationReleasesOperationAndPreservesSelection()
    {
        var tools = new ToolSelectionViewModel([]);
        using var document = new DocumentViewModel(CreateWorld(), tools, tools.TilePicker);
        var owner = new Window();
        owner.Show();
        try
        {
            Assert.Null(await ExpandWorldDialog.CropAsync(owner, document));
            document.Selection.SetRectangle(new Vector2Int32(30, 10), new Vector2Int32(129, 79));
            var crop = ExpandWorldDialog.CropAsync(owner, document);
            Assert.NotNull(document.Operation);
            Assert.Single(owner.OwnedWindows).Close(1);
            Assert.Null(await crop);
            Assert.Null(document.Operation);
            var expand = ExpandWorldDialog.ShowAsync(owner, document);
            var window = Assert.IsType<ExpandWorldDialog>(Assert.Single(owner.OwnedWindows));
            Dispatcher.UIThread.RunJobs();
            var model = Assert.IsType<ExpandWorldViewModel>(window.DataContext);
            Assert.Equal(200, model.NewWidth);
            Assert.Equal(100, model.NewHeight);
            Assert.Equal(8400, model.MaximumWidth);
            Assert.Equal(2400, model.MaximumHeight);
            window.FindControl<Slider>("WidthSlider")!.Value = 250;
            Assert.Equal(250, model.NewWidth);
            window.Close(false);
            Assert.Null(await expand);
            Assert.Null(document.Operation);
            Assert.True(document.Selection.IsActive);
            Assert.False(document.IsModified);
        }
        finally { owner.Close(); }
    }
}
