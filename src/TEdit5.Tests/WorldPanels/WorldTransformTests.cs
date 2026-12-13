using Avalonia.Controls;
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

    [Test]
    public async Task ExpandCentersOddDifferencesAndCopiesWithoutValidationOrSharedState()
    {
        var source = CreateWorld();
        var copy = WorldTransform.Expand(source, 251, 121);
        await Assert.That(copy.Size).IsEqualTo(new Vector2Int32(251, 121));
        await Assert.That(copy.RightWorld).IsEqualTo(251 * 16);
        await Assert.That(copy.BottomWorld).IsEqualTo(121 * 16);
        await Assert.That(copy.Tiles[24, 10].IsEmpty).IsTrue();
        await Assert.That(copy.Tiles[56, 25]).IsEqualTo(source.Tiles[31, 15]);
        await Assert.That(copy.Tiles[224, 109]).IsEqualTo(source.Tiles[199, 99]);
        await Assert.That(copy.Tiles[225, 110].IsEmpty).IsTrue();
        await Assert.That(copy.SpawnX).IsEqualTo(65);
        await Assert.That(copy.SpawnY).IsEqualTo(35);
        await Assert.That(copy.TeamSpawns[0].X).IsEqualTo(65);
        await Assert.That(copy.GroundLevel).IsEqualTo(45);
        await Assert.That(copy.RockLevel).IsEqualTo(70);
        await Assert.That(copy.TreeX0).IsEqualTo(75);
        await Assert.That(copy.DungeonX).IsEqualTo(215);
        await Assert.That(copy.NPCs[0].Position.X).IsEqualTo(60 * 16 + 2);
        await Assert.That(copy.NPCs[0].Home.Y).IsEqualTo(26);
        await Assert.That(copy.WorldGUID).IsEqualTo(source.WorldGUID);
        await Assert.That(copy.FileRevision).IsEqualTo(source.FileRevision);
        await Assert.That(copy.CreativePowers.GetPowerBool(CreativePowerId.time_setfrozen)).IsTrue();

        copy.NPCs[0].Home.X = 0;
        copy.Tiles[56, 25] = default;
        copy.Chests[0].Items[0].NetId = 2;
        copy.Bestiary.NPCKills.Clear();
        await Assert.That(source.Tiles[31, 15].WireBlue).IsTrue();
        await Assert.That(source.NPCs[0].Home.X).IsEqualTo(35);
        await Assert.That(source.Chests[0].Items[0].NetId).IsEqualTo(0);
        await Assert.That(source.Bestiary.NPCKills["Zombie"]).IsEqualTo(15);
        await Assert.That(source.FileRevision).IsEqualTo(12u);
    }

    [Test]
    [Arguments(true, 41, 83)]
    [Arguments(false, 0, 0)]
    public async Task CropKeepsOnlySelectedObjectsAndRepositionsThem(bool borders, int margin, int extra)
    {
        var source = CreateWorld();
        var copy = WorldTransform.Crop(source, new RectangleInt32(30, 10, 100, 70), borders);
        await Assert.That(copy.Size).IsEqualTo(new Vector2Int32(100 + extra, 70 + extra));
        await Assert.That(copy.Tiles[margin + 1, margin + 5]).IsEqualTo(source.Tiles[31, 15]);
        await Assert.That(copy.SpawnX).IsEqualTo(margin + 10);
        await Assert.That(copy.SpawnY).IsEqualTo(margin + 15);
        await Assert.That(copy.DungeonX).IsEqualTo(copy.TilesWide / 2);
        await Assert.That(copy.Chests.ShouldHaveSingleItem().X).IsEqualTo(margin + 10);
        await Assert.That(copy.Signs.ShouldHaveSingleItem().Y).IsEqualTo(margin + 8);
        await Assert.That(copy.PressurePlates.ShouldHaveSingleItem().PosX).IsEqualTo(margin + 20);
        await Assert.That(copy.PlayerRooms.ShouldHaveSingleItem().Home.X).IsEqualTo(margin + 5);
        await Assert.That(copy.TileEntities.ShouldHaveSingleItem().PosX).IsEqualTo(margin + 2);
        await Assert.That(copy.TileEntities[0].Id).IsEqualTo(45);
        await Assert.That(copy.Mobs).IsEmpty();
        await Assert.That(source.Chests.Count).IsEqualTo(2);
        await Assert.That(source.Mobs).HasSingleItem();
        await Assert.That(source.Chests[0].X).IsEqualTo(40);
        await Assert.That(source.TeamSpawns[0].X).IsEqualTo(40);
        await Assert.That(source.FileRevision).IsEqualTo(12u);
    }

    [Test]
    public async Task ExpandedWorldCanBeSerializedAndOpenedInMemory()
    {
        var source = CreateWorld();
        var expanded = WorldTransform.Expand(source, 300, 200);
        using var memory = new MemoryStream();
        using var writer = new BinaryWriter(memory);
        World.SaveV2(expanded, writer);
        using var reader = new BinaryReader(memory);
        var loaded = new World { Version = expanded.Version };
        World.LoadV2(reader, loaded);
        await Assert.That(loaded.Size).IsEqualTo(expanded.Size);
        await Assert.That(loaded.WorldGUID).IsEqualTo(expanded.WorldGUID);
        await Assert.That(loaded.Tiles[81, 65].WireBlue).IsTrue();
        await Assert.That(source.Chests.Count).IsEqualTo(2);
        await Assert.That(source.FileRevision).IsEqualTo(12u);
    }

    [Test]
    public async Task InvalidDimensionsAndUnsupportedFilesNeverAlterSource()
    {
        var world = CreateWorld();
        await Assert.That(() => WorldTransform.Expand(world, 199, 100)).ThrowsExactly<ArgumentOutOfRangeException>();
        await Assert.That(() => WorldTransform.Crop(world, new RectangleInt32(100, 0, 101, 80), false)).ThrowsExactly<ArgumentOutOfRangeException>();
        world.IsTModLoader = true;
        await Assert.That(() => WorldTransform.Expand(world, 250, 150)).ThrowsExactly<NotSupportedException>();
        await Assert.That(world.FileRevision).IsEqualTo(12u);
        await Assert.That(world.Size).IsEqualTo(new Vector2Int32(200, 100));
    }

    [Test, TestExecutor<HeadlessExecutor>]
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
            owner.OwnedWindows.ShouldHaveSingleItem().Close(0);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            owner.OwnedWindows.ShouldHaveSingleItem().Close(0);
            var cropped = (await crop).ShouldBeOfType<World>();
            await Assert.That(cropped.Size).IsEqualTo(new Vector2Int32(183, 153));
            await Assert.That(document.Operation).IsNull();
            var expand = ExpandWorldDialog.ShowAsync(owner, document);
            var dialog = owner.OwnedWindows.ShouldHaveSingleItem().ShouldBeOfType<ExpandWorldDialog>();
            var model = dialog.DataContext.ShouldBeOfType<ExpandWorldViewModel>();
            model.NewHeight = 150;
            dialog.Close(true);
            var expanded = (await expand).ShouldBeOfType<World>();
            await Assert.That(expanded.Size).IsEqualTo(new Vector2Int32(200, 150));
            await Assert.That(document.World.Size).IsEqualTo(new Vector2Int32(200, 100));
            await Assert.That(document.Selection.IsActive).IsTrue();
            await Assert.That(document.Operation).IsNull();
            await Assert.That(document.IsModified).IsFalse();
        }
        finally { owner.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task DialogCancellationReleasesOperationAndPreservesSelection()
    {
        var tools = new ToolSelectionViewModel([]);
        using var document = new DocumentViewModel(CreateWorld(), tools, tools.TilePicker);
        var owner = new Window();
        owner.Show();
        try
        {
            await Assert.That(await ExpandWorldDialog.CropAsync(owner, document)).IsNull();
            document.Selection.SetRectangle(new Vector2Int32(30, 10), new Vector2Int32(129, 79));
            var crop = ExpandWorldDialog.CropAsync(owner, document);
            await Assert.That(document.Operation).IsNotNull();
            owner.OwnedWindows.ShouldHaveSingleItem().Close(1);
            await Assert.That(await crop).IsNull();
            await Assert.That(document.Operation).IsNull();
            var expand = ExpandWorldDialog.ShowAsync(owner, document);
            var window = owner.OwnedWindows.ShouldHaveSingleItem().ShouldBeOfType<ExpandWorldDialog>();
            Dispatcher.UIThread.RunJobs();
            var model = window.DataContext.ShouldBeOfType<ExpandWorldViewModel>();
            await Assert.That(model.NewWidth).IsEqualTo(200);
            await Assert.That(model.NewHeight).IsEqualTo(100);
            await Assert.That(model.MaximumWidth).IsEqualTo(8400);
            await Assert.That(model.MaximumHeight).IsEqualTo(2400);
            window.FindControl<Slider>("WidthSlider")!.Value = 250;
            await Assert.That(model.NewWidth).IsEqualTo(250);
            window.Close(false);
            await Assert.That(await expand).IsNull();
            await Assert.That(document.Operation).IsNull();
            await Assert.That(document.Selection.IsActive).IsTrue();
            await Assert.That(document.IsModified).IsFalse();
        }
        finally { owner.Close(); }
    }
}
