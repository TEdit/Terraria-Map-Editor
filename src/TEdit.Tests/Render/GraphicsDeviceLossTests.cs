using System.Runtime.InteropServices;
using SharpDX;
using TEdit.Tests.Scripting;
using TEdit.UI.Xaml.XnaContentHost;
using Shouldly;

namespace TEdit.Tests.Render;

[NotInParallel]
public class GraphicsDeviceLossTests
{
    [Test]
    [Arguments(unchecked((int)0x887A0005))]
    [Arguments(unchecked((int)0x887A0006))]
    [Arguments(unchecked((int)0x887A0007))]
    public async Task NativeGraphicsExceptionPausesTheViewportOnce(int result)
    {
        await ProductionExecutionTests.Ui.Value.InvokeAsync(() =>
        {
            using var control = new GraphicsDeviceControl();
            int notices = 0;
            control.GraphicsFailed += (_, _) => notices++;
            var failure = new InvalidOperationException("Graphics operation failed", new SharpDXException(new Result(result)));

            control.RunGraphicsWork(() => throw failure).ShouldBeFalse();
            control.HasGraphicsFailure.ShouldBeTrue();
            control.RunGraphicsWork(() => throw new InvalidOperationException("Disabled GPU work ran")).ShouldBeFalse();
            control.StopForDeviceLoss(result).ShouldBeTrue();
            notices.ShouldBe(1);
        }).Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Test]
    public async Task NativeStatusDetectsDeviceLossWithoutAnException()
    {
        await ProductionExecutionTests.Ui.Value.InvokeAsync(() =>
        {
            using var control = new GraphicsDeviceControl();
            control.StopForDeviceLoss(0).ShouldBeFalse();
            control.RunGraphicsWork(() => { }).ShouldBeTrue();
            control.StopForDeviceLoss(unchecked((int)0x887A0005)).ShouldBeTrue();
            control.HasGraphicsFailure.ShouldBeTrue();
        }).Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Test]
    public async Task UnrelatedGraphicsErrorStillPropagates()
    {
        await ProductionExecutionTests.Ui.Value.InvokeAsync(() =>
        {
            using var control = new GraphicsDeviceControl();
            var failure = new COMException("Unexpected failure", unchecked((int)0x80004005));
            Should.Throw<COMException>(() => control.RunGraphicsWork(() => throw failure)).ShouldBeSameAs(failure);
            control.HasGraphicsFailure.ShouldBeFalse();
        }).Task.WaitAsync(TimeSpan.FromSeconds(10));
    }
}
