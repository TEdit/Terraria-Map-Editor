using TEdit.Render;
using TEdit.Tests.Scripting;
using Shouldly;

namespace TEdit.Tests.Render;

[NotInParallel]
public class MinimapSnapshotTests
{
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
