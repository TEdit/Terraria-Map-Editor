using System.IO;
using TEdit.Render;
using TEdit.Terraria;
using TEdit.Terraria.TModLoader;
using TEdit.Tests.Scripting;
using TEdit.ViewModel;
using Shouldly;

namespace TEdit.Tests.Render;

[NotInParallel]
public class MinimapSnapshotTests
{
    [Test]
    public async Task ExplorerPreviewKeepsEditorResolutionAndUsesEachSidecarsOwnColors()
    {
        await ProductionExecutionTests.Ui.Value.InvokeAsync(() =>
        {
            var previous = RenderMiniMap.Resolution;
            var tiles = WorldConfiguration.TileProperties.ToArray();
            var walls = WorldConfiguration.WallProperties.ToArray();
            try
            {
                RenderMiniMap.Resolution = 7;
                foreach (var name in new[] { "PreviewOne", "PreviewTwo" })
                {
                    var data = new TwldData
                    {
                        TileMap = [new() { ModName = name, Name = "Ore" }],
                        WallMap = [new() { ModName = name, Name = "Wall" }],
                        ModTileGrid = { [(0, 0)] = new() },
                        ModWallGrid = { [(1, 0)] = new() }
                    };
                    var world = new World(4, 4, name) { Tiles = new Tile[4, 4], TwldData = data };
                    TwldFile.ApplyToWorld(world, data);
                    world.Tiles[0, 0].FullBrightBlock = true;
                    world.Tiles[1, 0].FullBrightWall = true;
                    var bitmap = RenderMiniMap.RenderPreview(world);
                    var pixels = new byte[4 * 4 * 4];
                    bitmap.CopyPixels(pixels, 4 * 4, 0);
                    for (int x = 0; x < 2; x++)
                    {
                        var color = TwldFile.GenerateModColor(name + (x == 0 ? ":Ore" : ":Wall"));
                        // WPF uses a fixed-point alpha conversion when packing BGRA pixels.
                        pixels[4 * x].ShouldBe((byte)(color.B * 255 >> 8));
                        pixels[4 * x + 1].ShouldBe((byte)(color.G * 255 >> 8));
                        pixels[4 * x + 2].ShouldBe((byte)(color.R * 255 >> 8));
                    }
                    RenderMiniMap.Resolution.ShouldBe(7);
                }
                WorldConfiguration.TileProperties.ToArray().ShouldBe(tiles);
                WorldConfiguration.WallProperties.ToArray().ShouldBe(walls);
            }
            finally { RenderMiniMap.Resolution = previous; }
        }).Task.WaitAsync(TimeSpan.FromSeconds(15));
    }

    [Test]
    public void ExplorerCacheNeverReusesModdedPixelsAfterSidecarChanges()
    {
        var directory = Directory.CreateTempSubdirectory("TEdit-Explorer-");
        try
        {
            var path = Path.Combine(directory.FullName, "preview.wld");
            File.WriteAllBytes(path, [1]);
            File.WriteAllBytes(path + ".bak", [2]);
            var vanilla = WorldExplorerViewModel.PreviewCacheFile(path);
            vanilla.ShouldNotBeNull();
            var sidecar = Path.ChangeExtension(path, ".twld");
            File.WriteAllBytes(sidecar, [3]);
            WorldExplorerViewModel.PreviewCacheFile(path).ShouldBeNull();
            WorldExplorerViewModel.PreviewCacheFile(path + ".bak").ShouldBeNull();
            File.Delete(sidecar);
            WorldExplorerViewModel.PreviewCacheFile(path).ShouldBe(vanilla);
            File.WriteAllBytes(path, [4, 5]);
            WorldExplorerViewModel.PreviewCacheFile(path).ShouldNotBe(vanilla);
        }
        finally { directory.Delete(true); }
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task BackgroundRenderUsesCapturedTilesAndMatchesFullRender(bool showBackground)
    {
        await ProductionExecutionTests.Ui.Value.InvokeAsync(async () =>
        {
            var world = TestWorldFactory.CreateSmallWorld();
            var bitmap = RenderMiniMap.Render(world, showBackground: showBackground);
            var stride = bitmap.PixelWidth * sizeof(int);
            var before = new int[bitmap.PixelWidth * bitmap.PixelHeight];
            bitmap.CopyPixels(before, stride, 0);

            var render = RenderMiniMap.CaptureMinimap(world, bitmap, showBackground);
            world.Tiles[1, 1].IsActive = true;
            world.Tiles[1, 1].Type = 1;
            (await Task.Run(render)).ShouldBe(before);

            var pixels = await Task.Run(RenderMiniMap.CaptureMinimap(world, bitmap, showBackground));
            var fullRender = RenderMiniMap.Render(world, showBackground: showBackground);
            var expected = new int[pixels.Length];
            fullRender.CopyPixels(expected, stride, 0);
            expected.ShouldNotBe(before);

            RenderMiniMap.TryApplyMinimap(bitmap, pixels).ShouldBeTrue();
            var updated = new int[pixels.Length];
            bitmap.CopyPixels(updated, stride, 0);
            updated.ShouldBe(expected);
        }).Task.Unwrap().WaitAsync(TimeSpan.FromSeconds(15));
    }
}
