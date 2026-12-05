using System.Drawing;
using Shouldly;
using TEdit.UI;
using Xunit;

namespace TEdit.Tests.Configuration;

public class WindowPlacementTests
{
    [Fact]
    public void FitToWorkAreas_PreservesPositionOnMonitorLeftOfPrimary()
    {
        var saved = new Rectangle(-1600, 50, 1000, 700);
        var workArea = new Rectangle(-1920, 0, 1920, 1040);

        WindowPlacement.FitToWorkAreas(saved, workArea, [workArea]).ShouldBe(saved);
    }

    [Fact]
    public void FitToWorkAreas_PreservesWindowSpanningConnectedMonitors()
    {
        var saved = new Rectangle(-700, 50, 1600, 700);
        var left = new Rectangle(-1920, 0, 1920, 1040);
        var primary = new Rectangle(0, 0, 1920, 1040);

        WindowPlacement.FitToWorkAreas(saved, primary, [left, primary]).ShouldBe(saved);
    }

    [Fact]
    public void FitToWorkAreas_MovesWindowOntoAvailableScreen()
    {
        var saved = new Rectangle(2020, 600, 1200, 900);
        var workArea = new Rectangle(0, 0, 1920, 1040);

        WindowPlacement.FitToWorkAreas(saved, workArea, [workArea]).ShouldBe(new Rectangle(720, 140, 1200, 900));
    }

    [Fact]
    public void FitToWorkAreas_ShrinksWindowForSmallerScreenAndRespectsTaskbar()
    {
        var saved = new Rectangle(-2300, 0, 2400, 1600);
        var workArea = new Rectangle(0, 40, 1280, 760);

        WindowPlacement.FitToWorkAreas(saved, workArea, [workArea]).ShouldBe(new Rectangle(0, 40, 1280, 760));
    }
}
