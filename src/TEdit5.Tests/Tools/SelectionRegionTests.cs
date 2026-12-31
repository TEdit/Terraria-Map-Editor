using TEdit.Editor;
using TEdit.Geometry;

namespace TEdit5.Tests.Tools;

public class SelectionRegionTests
{
    private static readonly RectangleInt32 World = new(0, 0, 20, 20);

    [Test]
    public void EmptyResultsHaveNoTilesOrResidualBounds()
    {
        var empty = SelectionRegion.Empty;
        empty.Count.ShouldBe(0);
        empty.Bounds.ShouldBe(default);
        empty.IsRectangle.ShouldBeFalse();
        empty.Contains(0, 0).ShouldBeFalse();
        empty.Runs(World).ShouldBeEmpty();
        empty.Resize(World).ShouldBeSameAs(empty);
        SelectionRegion.Rectangle(new(4, 5, 0, 1)).ShouldBeSameAs(empty);
        SelectionRegion.Ellipse(new(4, 5, -1, 3)).ShouldBeSameAs(empty);
        SelectionRegion.Stroke([], 1, World).ShouldBeSameAs(empty);
        SelectionRegion.Polygon([new(1, 1), new(2, 2)], World).ShouldBeSameAs(empty);
        SelectionRegion.FromPredicate(World, (_, _) => false).ShouldBeSameAs(empty);
    }

    [Test]
    public void SolidRectanglesUseExclusiveRightAndBottomAndClipEachRun()
    {
        var region = SelectionRegion.Rectangle(new(-2, 18, 5, 4));
        region.IsRectangle.ShouldBeTrue();
        region.Count.ShouldBe(20);
        region.Contains(-2, 18).ShouldBeTrue();
        region.Contains(3, 18).ShouldBeFalse();
        region.Contains(0, 22).ShouldBeFalse();
        region.Runs(World).ShouldBe(new[] { (0, 18, 3), (0, 19, 3) });
        region.Runs(new(1, 18, 0, 4)).ShouldBeEmpty();
    }

    [Test]
    public void PredicateIsSnapshottedAndCroppedWithoutLosingHoles()
    {
        int hole = 6;
        var region = SelectionRegion.FromPredicate(World,
            (x, y) => x is >= 3 and <= 9 && y is 4 or 5 && x != hole);
        hole = 7;

        region.Bounds.ShouldBe(new RectangleInt32(3, 4, 7, 2));
        region.Count.ShouldBe(12);
        region.IsRectangle.ShouldBeFalse();
        region.Contains(6, 5).ShouldBeFalse();
        region.Runs(new(4, 4, 5, 2)).ShouldBe(new[] { (4, 4, 2), (7, 4, 2), (4, 5, 2), (7, 5, 2) });
    }

    [Test]
    public void EvenEllipseIsSymmetricAndSingleColumnEllipseRemainsSelectable()
    {
        var ellipse = SelectionRegion.Ellipse(new(3, 5, 4, 4));
        ellipse.Count.ShouldBe(12);
        ellipse.Runs(World).ShouldBe(new[] { (4, 5, 2), (3, 6, 4), (3, 7, 4), (4, 8, 2) });
        SelectionRegion.Ellipse(new(5, 6, 1, 9)).Count.ShouldBe(9);
    }

    [Test]
    public void PolygonClosesAndIncludesBothLobesOfASelfIntersection()
    {
        Vector2Int32[] points = [new(0, 0), new(4, 4), new(0, 4), new(4, 0)];
        var polygon = SelectionRegion.Polygon(points, new(1, 0, 3, 5));
        polygon.Runs(World).ShouldBe(new[] { (1, 0, 3), (1, 1, 3), (2, 2, 1), (1, 3, 3), (1, 4, 3) });
        polygon.Count.ShouldBe(13);
        polygon.Contains(1, 2).ShouldBeFalse();
    }

    [Test]
    public void BrushInterpolatesSparsePointsAndClipsRoundCaps()
    {
        var stroke = SelectionRegion.Stroke([new(0, 3), new(4, 3)], 1, World);
        stroke.Runs(World).ShouldBe(new[] { (0, 2, 5), (0, 3, 6), (0, 4, 5) });
        stroke.Count.ShouldBe(16);
        SelectionRegion.Stroke([new(3, 3)], 1, World).Count.ShouldBe(5);
        SelectionRegion.Stroke([new(1, 1), new(5, 5)], 0, World).Count.ShouldBe(5);
    }

    [Test]
    public void WandStopsAtDiagonalContactsUnlessGlobal()
    {
        var area = new RectangleInt32(3, 4, 4, 4);
        static bool Match(int x, int y) => (x, y) is (3, 4) or (4, 4) or (4, 5) or (5, 6);
        var local = SelectionRegion.Wand(area, new(4, 4), Match, contiguous: true);
        local.Count.ShouldBe(3);
        local.Bounds.ShouldBe(new RectangleInt32(3, 4, 2, 2));
        local.Contains(5, 6).ShouldBeFalse();
        SelectionRegion.Wand(area, new(4, 4), Match, contiguous: false).Count.ShouldBe(4);
        SelectionRegion.Wand(area, new(3, 5), Match, contiguous: true).Count.ShouldBe(0);
        SelectionRegion.Wand(area, new(2, 4), (_, _) => throw new Exception(), contiguous: true)
            .ShouldBeSameAs(SelectionRegion.Empty);
    }

    [Test]
    public void CombiningMasksPreservesTheInputsAndTrimsTheOutput()
    {
        var full = SelectionRegion.Rectangle(new(1, 1, 5, 5));
        var center = SelectionRegion.Rectangle(new(2, 2, 3, 3));
        var ring = full.Combine(center, SelectionCombine.Subtract);
        ring.Count.ShouldBe(16);
        ring.Contains(3, 3).ShouldBeFalse();
        ring.Combine(center, SelectionCombine.Replace).ShouldBeSameAs(center);
        ring.Combine(center, SelectionCombine.Add).IsRectangle.ShouldBeTrue();
        ring.Combine(center, SelectionCombine.Intersect).ShouldBeSameAs(SelectionRegion.Empty);
        ring.Combine(full, SelectionCombine.Xor).Bounds.ShouldBe(center.Bounds);
        ring.Combine(SelectionRegion.Empty, SelectionCombine.Intersect).Count.ShouldBe(0);
        SelectionRegion.Empty.Combine(ring, SelectionCombine.Add).ShouldBeSameAs(ring);
        full.Count.ShouldBe(25);
        full.Contains(3, 3).ShouldBeTrue();
    }

    [Test]
    public void CombiningOffsetMasksMatchesTileByTileOperations()
    {
        var clip = new RectangleInt32(-12, -8, 64, 32);
        var shape = SelectionRegion.FromPredicate(new(-2, 3, 23, 11), (x, y) => (x + y) % 3 != 0);
        var box = SelectionRegion.Rectangle(shape.Bounds);
        var corner = SelectionRegion.Rectangle(new(20, 13, 1, 1));
        var sparse = corner.Combine(SelectionRegion.Rectangle(new(-2, 3, 1, 1)), SelectionCombine.Add);
        foreach (var basis in new[] { shape, box, sparse })
        for (int offset = -8; offset <= 24; offset++)
        {
            var edit = SelectionRegion.FromPredicate(new(offset, offset % 8, 17, 16), (x, y) => (x ^ y) % 5 != 0);
            foreach (var mode in new[] { SelectionCombine.Add, SelectionCombine.Xor, SelectionCombine.Subtract })
            {
                var expected = SelectionRegion.FromPredicate(clip, (x, y) => mode switch
                {
                    SelectionCombine.Add => basis.Contains(x, y) || edit.Contains(x, y),
                    SelectionCombine.Xor => basis.Contains(x, y) ^ edit.Contains(x, y),
                    _ => basis.Contains(x, y) && !edit.Contains(x, y)
                });
                var actual = basis.Combine(edit, mode);
                actual.SameCells(expected).ShouldBeTrue();
                actual.Runs(clip).ShouldBe(expected.Runs(clip));
            }
        }
        sparse.Combine(corner, SelectionCombine.Subtract).Bounds.ShouldBe(new RectangleInt32(-2, 3, 1, 1));
        sparse.Count.ShouldBe(2);
        sparse.Contains(20, 13).ShouldBeTrue();
    }

    [Test]
    public void TranslationAndNearestNeighborResizePreserveGapsAndClipToTightBounds()
    {
        var source = SelectionRegion.FromPredicate(new(1, 2, 3, 2), (x, _) => x != 2);
        var moved = source.Translate(2, 4, World);
        moved.Runs(World).ShouldBe(new[] { (3, 6, 1), (5, 6, 1), (3, 7, 1), (5, 7, 1) });
        moved.Translate(-4, 0, World).Bounds.ShouldBe(new RectangleInt32(1, 6, 1, 2));
        moved.Translate(0, 20, World).ShouldBeSameAs(SelectionRegion.Empty);
        source.Resize(new(4, 5, 6, 1)).Runs(World).ShouldBe(new[] { (4, 5, 2), (8, 5, 2) });
        source.Resize(new(1, 1, 1, 1)).ShouldBeSameAs(SelectionRegion.Empty);
    }

    [Test]
    public void InflationAndErosionMatchSquareNeighborhoodsBeforeClipping()
    {
        var box = SelectionRegion.Rectangle(new(1, 1, 11, 11));
        var ring = box.Combine(SelectionRegion.Rectangle(new(5, 5, 3, 3)), SelectionCombine.Subtract);
        foreach (var source in new[] { box, ring })
        foreach (var clip in new[] { World, new RectangleInt32(3, 2, 6, 9) })
        foreach (int amount in new[] { -2, -1, 0, 1, 2 })
        {
            int radius = Math.Abs(amount);
            var actual = source.Inflate(amount, clip);
            int count = 0;
            for (int y = clip.Top; y < clip.Bottom; y++)
            for (int x = clip.Left; x < clip.Right; x++)
            {
                bool expected = amount < 0;
                for (int dy = -radius; dy <= radius; dy++)
                for (int dx = -radius; dx <= radius; dx++)
                {
                    bool selected = source.Contains(x + dx, y + dy);
                    expected = amount < 0 ? expected && selected : expected || selected;
                }
                actual.Contains(x, y).ShouldBe(expected);
                if (expected) count++;
            }
            actual.Count.ShouldBe(count);
        }
    }
}
