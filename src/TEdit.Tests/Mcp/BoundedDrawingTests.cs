using TEdit.Editor;
using TEdit.Geometry;
using TEdit.Scripting.Api;
using TEdit.Tests.Scripting;
using Shouldly;

namespace TEdit.Tests.Mcp;

[NotInParallel]
public class BoundedDrawingTests
{
    [Test]
    [Arguments("line", 2, 2, 0, 0, false, "0,0 1,1 2,2")]
    [Arguments("rectangle", 0, 0, 2, 2, false, "0,0 1,0 2,0 0,1 2,1 0,2 1,2 2,2")]
    [Arguments("ellipse", 0, 0, 3, 3, false, "1,0 2,0 0,1 3,1 0,2 3,2 1,3 2,3")]
    [Arguments("ellipse", 98, 97, 98, 99, true, "98,97 98,98 98,99")]
    [Arguments("fill", 98, 98, 99, 99, true, "98,98 99,98 98,99 99,99")]
    public void InclusiveGeometryAtWorldEdges(string shape, int x, int y, int endX, int endY, bool filled, string expected)
    {
        var world = ExecutionWorldFixture.Create();
        var spec = new DrawingSpec(shape, x, y, endX, endY, filled, 1, "wall", 1, false, -1);
        spec.Validate(world, null, out _).ShouldBeNull();
        spec.Points().OrderBy(p => p.Y).ThenBy(p => p.X).Select(p => $"{p.X},{p.Y}").ShouldBe(expected.Split(' '));
    }

    [Test]
    public void EvenBrushIncludesThePositiveEdgeAndHonorsTheWorkBudget()
    {
        var world = ExecutionWorldFixture.Create();
        var line = new DrawingSpec("line", 98, 98, 98, 98, false, 2, "tile", 1, false, -1);
        line.Validate(world, null, out _).ShouldBeNull();
        line.Points().Select(p => (p.X,p.Y)).ShouldBe(new[] { (98,98), (99,98), (98,99), (99,99) });
        (line with { EndX = 99 }).Validate(world, null, out _).ShouldBe("invalid_bounds");
        (line with { X = 15, Y = 15, EndX = 83, EndY = 83, Thickness = 32 }).Validate(world, null, out _).ShouldBe("drawing_limit");
    }

    [Test]
    [Arguments("line")]
    [Arguments("rectangle")]
    [Arguments("ellipse")]
    [Arguments("fill")]
    public void MaskAndSelectionAreExplicitAndInvalidRequestsDoNotWrite(string shape)
    {
        var world = ExecutionWorldFixture.Create();
        var spec = new DrawingSpec(shape, 1, 1, 3, 3, true, 1, "wall", 1, true, 2);
        var selection = new RectangleInt32(2, 2, 1, 1);
        var undo = new NoOpUndoManager();
        world.Tiles[2, 2].Wall = 2;
        world.Tiles[3, 3].Wall = 2;
        spec.Validate(world, selection, out _).ShouldBeNull();
        (spec with { EndY = world.TilesHigh }).Validate(world, selection, out _).ShouldBe("invalid_bounds");
        if (shape != "line") (spec with { EndX = 0 }).Validate(world, selection, out _).ShouldBe("invalid_bounds");
        spec.Validate(world, null, out _).ShouldBe("no_selection");
        (spec with { X = -1 }).Validate(world, selection, out _).ShouldBe("invalid_bounds");
        (spec with { Material = -1 }).Validate(world, selection, out _).ShouldBe("invalid_material");
        (spec with { Thickness = 33 }).Validate(world, selection, out _).ShouldBe("drawing_limit");
        (spec with { Material = int.MaxValue }).Validate(world, selection, out _).ShouldBe("unsupported_material");
        spec.Points().Count(p => spec.Paint(world, undo, selection, p)).ShouldBe(1);
        undo.SavedTiles.ShouldBe([(2, 2)]);
        spec.Points().ShouldNotContain(p => spec.Paint(world, undo, selection, p));
        world.Tiles[3, 3].Wall.ShouldBe((ushort)2);
    }
}
