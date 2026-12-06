using TEdit.Render;
using TEdit.Tests.Scripting;
using Xunit;

namespace TEdit.Tests.Render;

[Collection("Production editor")]
public class MinimapSnapshotTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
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
            Assert.Equal(before, await Task.Run(render));

            var pixels = await Task.Run(RenderMiniMap.CaptureMinimap(world, bitmap, showBackground));
            var fullRender = RenderMiniMap.Render(world, showBackground: showBackground);
            var expected = new int[pixels.Length];
            fullRender.CopyPixels(expected, stride, 0);
            Assert.NotEqual(before, expected);

            Assert.True(RenderMiniMap.TryApplyMinimap(bitmap, pixels));
            var updated = new int[pixels.Length];
            bitmap.CopyPixels(updated, stride, 0);
            Assert.Equal(expected, updated);
        }).Task.Unwrap().WaitAsync(TimeSpan.FromSeconds(15));
    }
}
