using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using TEdit.Editor;
using TEdit.Geometry;

namespace TEdit5.Controls;

// A separate visual lets the dots move without repainting the world or rebuilding its textures.
internal sealed class SelectionOutline : Control
{
    private readonly DispatcherTimer _animation = new() { Interval = TimeSpan.FromMilliseconds(90) };
    private readonly Pen[] _phases = new Pen[8];
    private int _phase;
    private StreamGeometry? _path;
    private (RectangleInt32 Bounds, SelectionRegion? Shape, Point Origin, double Zoom, Size Size) _last;

    public SelectionOutline()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        for (int i = 0; i < _phases.Length; i++)
        {
            // One repeating pattern keeps short edges in phase on stair steps and holes.
            double offset = i / 2d;
            var stripe = new LinearGradientBrush
            {
                StartPoint = new(offset, offset, RelativeUnit.Absolute),
                EndPoint = new(offset + 4, offset + 4, RelativeUnit.Absolute),
                SpreadMethod = GradientSpreadMethod.Repeat,
                GradientStops =
                {
                    new GradientStop(Colors.White, 0), new GradientStop(Colors.White, .5),
                    new GradientStop(Colors.Black, .5), new GradientStop(Colors.Black, 1)
                }
            };
            _phases[i] = new Pen(stripe, 1.5);
        }
        _animation.Tick += (_, _) =>
        {
            _phase = (_phase + 1) % _phases.Length;
            InvalidateVisual();
        };
        DetachedFromVisualTree += (_, _) => Clear();
    }

    internal bool IsAnimating => _animation.IsEnabled;

    internal void Clear()
    {
        _last = default;
        if (_path == null) return;
        _animation.Stop();
        _path = null;
        InvalidateVisual();
    }

    internal void Update(Selection selection, Point origin, double zoom, Size size)
    {
        // Below one pixel per tile the fill still shows the selection. Tracing every tiny
        // island of a world-wide wand selection here could create millions of line segments.
        if (!selection.IsActive || size.Width <= 0 || size.Height <= 0 ||
            (zoom < 1 && selection.Shape != null && selection.Count > 65536))
        {
            Clear();
            return;
        }
        var key = (selection.SelectionArea, selection.Shape, origin, zoom, size);
        if (_last == key) return;
        _last = key;
        int left = (int)Math.Floor(origin.X), top = (int)Math.Floor(origin.Y);
        var clip = new RectangleInt32(left, top, (int)Math.Ceiling(origin.X + size.Width / zoom) - left,
            (int)Math.Ceiling(origin.Y + size.Height / zoom) - top);
        var path = new StreamGeometry();
        Point Screen(int x, int y) => new((x - origin.X) * zoom, (y - origin.Y) * zoom);
        int segments = 0;
        using (var context = path.Open())
        {
            foreach (var (x, y, right, bottom) in Edges(selection.Region, clip))
            {
                var start = Screen(x, y);
                var end = Screen(right, bottom);
                if (end.X < 0 || end.Y < 0 || start.X > size.Width || start.Y > size.Height) continue;
                // A fragmented wand can expose four sides per tile. Keep the tint instead
                // of animating a partial outline when the visible geometry gets too large.
                if (++segments > 65536)
                {
                    segments = 0;
                    break;
                }
                context.BeginFigure(start, false);
                context.LineTo(end);
                context.EndFigure(false);
            }
        }
        _path = segments > 0 ? path : null;
        if (_path != null) _animation.Start();
        else _animation.Stop();
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (_path != null) context.DrawGeometry(null, _phases[_phase], _path);
    }

    // Emit only exposed sides. Clipping the viewport must never create a selection edge.
    internal static IEnumerable<(int X, int Y, int Right, int Bottom)> Edges(SelectionRegion region, RectangleInt32 clip)
    {
        var area = RectangleInt32.Intersect(region.Bounds, clip);
        if (area.Width <= 0 || area.Height <= 0) yield break;
        if (region.IsRectangle)
        {
            if (area.Left == region.Bounds.Left) yield return (area.Left, area.Top, area.Left, area.Bottom);
            if (area.Right == region.Bounds.Right) yield return (area.Right, area.Top, area.Right, area.Bottom);
            if (area.Top == region.Bounds.Top) yield return (area.Left, area.Top, area.Right, area.Top);
            if (area.Bottom == region.Bounds.Bottom) yield return (area.Left, area.Bottom, area.Right, area.Bottom);
            yield break;
        }

        foreach (var (x, y, width) in region.Runs(area))
        {
            int end = x + width;
            if (!region.Contains(x - 1, y)) yield return (x, y, x, y + 1);
            if (!region.Contains(end, y)) yield return (end, y, end, y + 1);
            for (int side = 0; side < 2; side++)
            {
                int neighbor = side == 0 ? y - 1 : y + 1;
                int col = x;
                while (col < end)
                {
                    while (col < end && region.Contains(col, neighbor)) col++;
                    int start = col;
                    while (col < end && !region.Contains(col, neighbor)) col++;
                    if (col > start) yield return (start, y + side, col, y + side);
                }
            }
        }
    }
}
