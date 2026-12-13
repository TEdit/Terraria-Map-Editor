using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TEdit.Terraria;
using TEdit5.ViewModels.WorldPanels;
using TEdit5.Views.WorldPanels;

namespace TEdit5.Tests.WorldPanels;

public class NewWorldTests
{
    [Test, TestExecutor<HeadlessExecutor>]
    public async Task DefaultsAndPresetsMatchNewWorldDialog()
    {
        var dialog = new NewWorldDialog(canGenerateOres: true);
        dialog.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var model = dialog.DataContext.ShouldBeOfType<NewWorldViewModel>();
            await Assert.That(model.Draft.TilesWide).IsEqualTo(4200);
            await Assert.That(model.Draft.TilesHigh).IsEqualTo(1200);
            await Assert.That(model.Draft.GroundLevel).IsEqualTo(350);
            await Assert.That(model.Draft.RockLevel).IsEqualTo(480);
            await Assert.That(model.Draft.GenerateGrass).IsTrue();
            await Assert.That(model.Draft.GenerateWalls).IsTrue();
            var expander = dialog.GetVisualDescendants().OfType<Expander>().Single();
            expander.IsExpanded = true;
            Dispatcher.UIThread.RunJobs();
            dialog.UpdateLayout();
            var oreOption = dialog.FindControl<CheckBox>("GenerateOres")!;
            await Assert.That(oreOption.IsEnabled).IsTrue();
            oreOption.IsChecked = true;
            await Assert.That(model.Draft.GenerateOres).IsTrue();
            var preset = expander.GetVisualDescendants().OfType<ComboBox>().Single();
            preset.SelectedIndex = 2;
            await Assert.That(model.Draft.CaveNoise).IsEqualTo(0.12);
            await Assert.That(model.Draft.CaveMultiplier).IsEqualTo(0.04);
            await Assert.That(model.Draft.CaveDensity).IsEqualTo(2);
        }
        finally
        {
            dialog.Close();
        }
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task GeneratedWorldSavesAndReopens(bool features)
    {
        var model = new NewWorldViewModel();
        var draft = model.Draft;
        draft.Title = "New world test";
        draft.TilesWide = 200;
        draft.TilesHigh = 450;
        draft.GroundLevel = 100;
        draft.RockLevel = 190;
        draft.GenerateOres = draft.GenerateCaves = draft.GenerateUnderworld = features;
        draft.HillSize = features ? 10 : 0;

        var world = await model.CreateAsync(null, CancellationToken.None);
        await Assert.That(world).IsNotSameReferenceAs(draft);
        await Assert.That(world.GenerateOres).IsEqualTo(features);
        await Assert.That(draft.Tiles).IsNull();
        await Assert.That(world.SpawnX).IsEqualTo(100);
        await Assert.That(world.SpawnY).IsEqualTo(90);
        await Assert.That(world.RightWorld).IsEqualTo(200 * 16);
        await Assert.That(world.BottomWorld).IsEqualTo(450 * 16);
        await Assert.That(world.Tiles[world.SpawnX, world.SpawnY].IsActive).IsFalse();
        if (!features)
        {
            await Assert.That(world.Tiles[50, 100].Type).IsEqualTo((ushort)Tile.TileType.GrassBlock);
            await Assert.That(world.Tiles[50, 120].Wall).IsEqualTo((ushort)Tile.WallType.DirtWall);
            await Assert.That(world.Tiles[50, 200].Type).IsEqualTo((ushort)Tile.TileType.StoneBlock);
        }
        else
        {
            await Assert.That(world.Tiles[50, 440].Type).IsEqualTo((ushort)Tile.TileType.AshBlock);
        }

        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.wld");
        try
        {
            await World.SaveAsync(world, path);
            var (loaded, error) = await World.LoadWorldAsync(path);
            await Assert.That(error).IsNull();
            await Assert.That(loaded.Title).IsEqualTo(world.Title);
            await Assert.That(loaded.WorldId).IsEqualTo(world.WorldId);
            await Assert.That(loaded.WorldGUID).IsEqualTo(world.WorldGUID);
            await Assert.That(loaded.Size).IsEqualTo(world.Size);
            await Assert.That(loaded.SpawnX).IsEqualTo(world.SpawnX);
            await Assert.That(loaded.Tiles[50, 440].Type).IsEqualTo(world.Tiles[50, 440].Type);
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".tmp");
        }
    }

    [Test]
    public async Task CancelledCreationLeavesDraftUntouched()
    {
        var model = new NewWorldViewModel();
        await Assert.That(() =>
            model.CreateAsync(null, new CancellationToken(canceled: true))).Throws<OperationCanceledException>();
        await Assert.That(model.Draft.Tiles).IsNull();
    }
}
