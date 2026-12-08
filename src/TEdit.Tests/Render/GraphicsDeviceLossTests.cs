using System.Runtime.InteropServices;
using SharpDX;
using TEdit.Tests.Scripting;
using TEdit.UI.Xaml.XnaContentHost;
using Xunit;

namespace TEdit.Tests.Render;

[Collection("Production editor")]
public class GraphicsDeviceLossTests
{
    [Theory]
    [InlineData(unchecked((int)0x887A0005))]
    [InlineData(unchecked((int)0x887A0006))]
    [InlineData(unchecked((int)0x887A0007))]
    public async Task NativeGraphicsExceptionPausesTheViewportOnce(int result)
    {
        await ProductionExecutionTests.Ui.Value.InvokeAsync(() =>
        {
            using var control = new GraphicsDeviceControl();
            int notices = 0;
            control.GraphicsFailed += (_, _) => notices++;
            var failure = new InvalidOperationException("Graphics operation failed", new SharpDXException(new Result(result)));

            Assert.False(control.RunGraphicsWork(() => throw failure));
            Assert.True(control.HasGraphicsFailure);
            Assert.False(control.RunGraphicsWork(() => throw new InvalidOperationException("Disabled GPU work ran")));
            Assert.True(control.StopForDeviceLoss(result));
            Assert.Equal(1, notices);
        }).Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task NativeStatusDetectsDeviceLossWithoutAnException()
    {
        await ProductionExecutionTests.Ui.Value.InvokeAsync(() =>
        {
            using var control = new GraphicsDeviceControl();
            Assert.False(control.StopForDeviceLoss(0));
            Assert.True(control.RunGraphicsWork(() => { }));
            Assert.True(control.StopForDeviceLoss(unchecked((int)0x887A0005)));
            Assert.True(control.HasGraphicsFailure);
        }).Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task UnrelatedGraphicsErrorStillPropagates()
    {
        await ProductionExecutionTests.Ui.Value.InvokeAsync(() =>
        {
            using var control = new GraphicsDeviceControl();
            var failure = new COMException("Unexpected failure", unchecked((int)0x80004005));
            Assert.Same(failure, Assert.Throws<COMException>(() => control.RunGraphicsWork(() => throw failure)));
            Assert.False(control.HasGraphicsFailure);
        }).Task.WaitAsync(TimeSpan.FromSeconds(10));
    }
}
