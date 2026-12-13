using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TEdit.Terraria;
using TEdit5.ViewModels.WorldPanels;
using TEdit5.Views.WorldPanels;

namespace TEdit5.Tests.WorldPanels;

public class NewWorldTests
{
    [AvaloniaFact]
    public void DefaultsAndPresetsMatchNewWorldDialog()
    {
        var dialog = new NewWorldDialog(canGenerateOres: true);
        dialog.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var model = Assert.IsType<NewWorldViewModel>(dialog.DataContext);
            Assert.Equal(4200, model.Draft.TilesWide);
            Assert.Equal(1200, model.Draft.TilesHigh);
            Assert.Equal(350, model.Draft.GroundLevel);
            Assert.Equal(480, model.Draft.RockLevel);
            Assert.True(model.Draft.GenerateGrass);
            Assert.True(model.Draft.GenerateWalls);
            var expander = dialog.GetVisualDescendants().OfType<Expander>().Single();
            expander.IsExpanded = true;
            Dispatcher.UIThread.RunJobs();
            dialog.UpdateLayout();
            var oreOption = dialog.FindControl<CheckBox>("GenerateOres")!;
            Assert.True(oreOption.IsEnabled);
            oreOption.IsChecked = true;
            Assert.True(model.Draft.GenerateOres);
            var preset = expander.GetVisualDescendants().OfType<ComboBox>().Single();
            preset.SelectedIndex = 2;
            Assert.Equal(0.12, model.Draft.CaveNoise);
            Assert.Equal(0.04, model.Draft.CaveMultiplier);
            Assert.Equal(2, model.Draft.CaveDensity);
        }
        finally
        {
            dialog.Close();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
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
        Assert.NotSame(draft, world);
        Assert.Equal(features, world.GenerateOres);
        Assert.Null(draft.Tiles);
        Assert.Equal(100, world.SpawnX);
        Assert.Equal(90, world.SpawnY);
        Assert.Equal(200 * 16, world.RightWorld);
        Assert.Equal(450 * 16, world.BottomWorld);
        Assert.False(world.Tiles[world.SpawnX, world.SpawnY].IsActive);
        if (!features)
        {
            Assert.Equal((ushort)Tile.TileType.GrassBlock, world.Tiles[50, 100].Type);
            Assert.Equal((ushort)Tile.WallType.DirtWall, world.Tiles[50, 120].Wall);
            Assert.Equal((ushort)Tile.TileType.StoneBlock, world.Tiles[50, 200].Type);
        }
        else
        {
            Assert.Equal((ushort)Tile.TileType.AshBlock, world.Tiles[50, 440].Type);
        }

        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.wld");
        try
        {
            await World.SaveAsync(world, path);
            var (loaded, error) = await World.LoadWorldAsync(path);
            Assert.Null(error);
            Assert.Equal(world.Title, loaded.Title);
            Assert.Equal(world.WorldId, loaded.WorldId);
            Assert.Equal(world.WorldGUID, loaded.WorldGUID);
            Assert.Equal(world.Size, loaded.Size);
            Assert.Equal(world.SpawnX, loaded.SpawnX);
            Assert.Equal(world.Tiles[50, 440].Type, loaded.Tiles[50, 440].Type);
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".tmp");
        }
    }

    [Fact]
    public async Task CancelledCreationLeavesDraftUntouched()
    {
        var model = new NewWorldViewModel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            model.CreateAsync(null, new CancellationToken(canceled: true)));
        Assert.Null(model.Draft.Tiles);
    }
}
