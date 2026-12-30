using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using TEdit.Geometry;

namespace TEdit5.Editor;

public enum Figure
{
    Rectangle, Ellipse, RoundedRectangle, Triangle, Diamond, Trapezoid,
    Polygon, Star, DoubleStar, SquareStar, Arrow, Donut, Pie, Segment,
    Crescent, Cog, Cloud, BoxCallout, OvalCallout, Tear, Heart, Spiral,
    Left, Right, Cross, QrCode
}

internal static class Figures
{
    internal static bool IsOpen(this Figure kind) => kind is Figure.Left or Figure.Right or Figure.Cross or Figure.Spiral;

    internal static (string Key, int Default, int Min, int Max) Parameter(this Figure kind) => kind switch
    {
        Figure.Polygon => ("shape_sides", 6, 3, 64),
        Figure.Star or Figure.DoubleStar or Figure.SquareStar => ("shape_points", kind == Figure.SquareStar ? 6 : 5, 3, 32),
        Figure.Spiral => ("shape_turns", 3, 1, 12),
        Figure.Cog => ("shape_teeth", 10, 4, 40),
        Figure.Cloud => ("shape_bubbles", 8, 3, 32),
        Figure.Pie => ("shape_angle", 270, 5, 360),
        Figure.Donut => ("shape_hole", 50, 5, 95),
        Figure.RoundedRectangle => ("shape_corner", 30, 1, 100),
        _ => ("", 0, 0, 0)
    };
}

internal readonly partial record struct ShapeFrame
{
    // Curves and corners share the same tile mapping for handles, brush strokes and fills.
    public Vector2Int32[][] Paths(Figure kind, int parameter)
    {
        int samples = 4 * Math.Clamp((int)Math.Ceiling(Math.Sqrt(Math.Max(Width, Height)) * 2), 8, 256);
        return kind switch
        {
            Figure.Rectangle => [Map([new(-1, -1), new(1, -1), new(1, 1), new(-1, 1)])],
            Figure.Ellipse => [Map(Radial(samples))],
            Figure.RoundedRectangle => [Map(Rounded(samples, parameter / 100d, false))],
            Figure.Triangle => [Map(Radial(3))],
            Figure.Diamond => [Map(Radial(4))],
            Figure.Trapezoid => [Map([new(-.5, -1), new(.5, -1), new(1, 1), new(-1, 1)])],
            Figure.Polygon => [Map(Radial(parameter))],
            Figure.Star => [Map(Radial(2 * parameter, .382))],
            Figure.DoubleStar => [Map(Radial(4 * parameter, .45, .75))],
            Figure.SquareStar => [Map(Teeth(parameter, .5, .5))],
            Figure.Arrow => [Map([new(-1, 0), new(-.5, -1), new(-.5, -.4), new(.5, -.4), new(.5, -1),
                new(1, 0), new(.5, 1), new(.5, .4), new(-.5, .4), new(-.5, 1)])],
            Figure.Donut => Ring(samples, parameter / 100d),
            Figure.Pie when parameter == 360 => [Map(Radial(samples))],
            Figure.Pie => [Map([new(0, 0), .. Arc(samples, 0, parameter * Math.PI / 180)], unitCircle: true)],
            Figure.Segment => [Map(Arc(samples, -.65 * Math.PI, .65 * Math.PI).ToArray())],
            Figure.Crescent => [Map(Crescent(samples))],
            Figure.Cog => Ring(samples, .33, Teeth(parameter, .76, .33)),
            Figure.Cloud => [Map(Cloud(parameter, samples))],
            Figure.BoxCallout => [Map(Rounded(samples, .35, true))],
            Figure.OvalCallout => [Map([.. Arc(samples, Math.PI * 1.2, Math.PI * 3), new(-.65, 1.65)])],
            Figure.Tear => [Map([new(0, -1.45), .. Arc(samples, Math.PI * .25, Math.PI * 1.75)])],
            Figure.Heart => [Map(Heart(samples))],
            Figure.Spiral => [Map(Spiral(samples, parameter), unitCircle: true)],
            Figure.Left => [Map([new(-1, -1), new(1, 1)])],
            Figure.Right => [Map([new(-1, 1), new(1, -1)])],
            Figure.Cross => [Map([new(-1, -1), new(1, 1)]), Map([new(-1, 1), new(1, -1)])],
            Figure.QrCode => [], // Square modules are rasterized directly.
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }

    private Vector2Int32[][] Ring(int samples, double hole, Point[]? outer = null)
    {
        var edge = Map(outer ?? Radial(samples));
        int size = Math.Min(Width, Height);
        // Keep a tile between the inner and outer boundaries on small shapes.
        return size < 5 ? [edge] : [edge, Map(Radial(samples), Math.Min(hole, 1 - 3d / (size - 1)))];
    }

    private static Point Polar(double angle, double radius = 1)
    {
        var (sin, cos) = Math.SinCos(angle);
        return new(sin * radius, -cos * radius);
    }

    private static IEnumerable<Point> Arc(int count, double start, double end)
    {
        for (int i = 0; i <= count; i++)
            yield return Polar(start + (end - start) * i / count);
    }

    private static Point[] Radial(int count, double inner = 1, double secondary = 1)
    {
        var ring = new Point[count];
        for (int i = 0; i < count; i++)
            ring[i] = Polar(i * Math.Tau / count, i % 2 != 0 ? inner : i % 4 == 2 ? secondary : 1);
        return ring;
    }

    private static Point[] Teeth(int count, double root, double width)
    {
        var ring = new Point[count * 4];
        double step = Math.Tau / count, half = step * width / 2;
        for (int i = 0; i < count; i++)
        {
            double a = i * step;
            ring[4 * i] = Polar(a - step * .32, root);
            ring[4 * i + 1] = Polar(a - half);
            ring[4 * i + 2] = Polar(a + half);
            ring[4 * i + 3] = Polar(a + step * .32, root);
        }
        return ring;
    }

    private static Point[] Rounded(int samples, double r, bool callout)
    {
        var points = new List<Point>();
        for (int i = 0; i < 4; i++)
        {
            var center = new Vector(i < 2 ? 1 - r : r - 1, i is 1 or 2 ? 1 - r : r - 1);
            foreach (var p in Arc(samples / 4, i * Math.PI / 2, (i + 1) * Math.PI / 2))
                points.Add(p * r + center);
            if (callout && i == 1)
                points.AddRange([new(0, 1), new(-.65, 1.65), new(-.45, 1)]);
        }
        return points.ToArray();
    }

    private static Point[] Cloud(int count, int samples)
    {
        int steps = Math.Max(8, samples / count);
        var ring = new Point[count * steps];
        double half = Math.PI / count, radius = Math.Sin(half);
        for (int i = 0; i < count; i++)
        for (int j = 0; j < steps; j++)
        {
            double a = i * 2 * half;
            ring[i * steps + j] = Polar(a, Math.Cos(half)) +
                (Vector)Polar(a + (j / (double)steps - .5) * Math.PI, radius);
        }
        return ring;
    }

    private static Point[] Heart(int samples)
    {
        var ring = new Point[samples];
        for (int i = 0; i < samples; i++)
        {
            double t = i * Math.Tau / samples;
            ring[i] = new(16 * Math.Pow(Math.Sin(t), 3),
                -13 * Math.Cos(t) + 5 * Math.Cos(2*t) + 2 * Math.Cos(3*t) + Math.Cos(4*t));
        }
        return ring;
    }

    private static Point[] Spiral(int samples, int turns)
    {
        int steps = samples * turns;
        var line = new Point[steps + 1];
        for (int i = 0; i <= steps; i++)
            line[i] = Polar(i * Math.Tau / samples, (double)i / steps);
        return line;
    }

    private static Point[] Crescent(int samples)
    {
        // The default brush removes a circle of radius 3/4, offset by half a radius.
        // Trace only the exposed arcs between the two circle intersections.
        const double offset = .5, radius = .75;
        double x = (1 + offset * offset - radius * radius) / (2 * offset);
        double outer = Math.Acos(x), inner = Math.Acos((x - offset) / radius);
        var path = new Point[samples * 2];
        for (int i = 0; i < samples; i++)
        {
            double t = (double)i / samples;
            var (sin, cos) = Math.SinCos(outer + (Math.Tau - 2 * outer) * t);
            path[i] = new(cos, sin);
            (sin, cos) = Math.SinCos(-inner - (Math.Tau - 2 * inner) * t);
            path[samples + i] = new(offset + radius * cos, radius * sin);
        }
        return path;
    }

    private Vector2Int32[] Map(Point[] ring, double scale = 1, bool unitCircle = false)
    {
        // Fit the actual silhouette, including odd-sided polygons, to the numeric size.
        double left = unitCircle ? -1 : ring.Min(p => p.X);
        double top = unitCircle ? -1 : ring.Min(p => p.Y);
        double w = unitCircle ? 2 : ring.Max(p => p.X) - left;
        double h = unitCircle ? 2 : ring.Max(p => p.Y) - top;
        var points = new Vector2Int32[ring.Length];
        for (int i = 0; i < ring.Length; i++)
        {
            var p = Center + Transform(((ring[i].X - left) / w - .5) * (Width - 1) * scale,
                ((ring[i].Y - top) / h - .5) * (Height - 1) * scale);
            points[i] = new((int)Math.Floor(p.X + 1e-8), (int)Math.Floor(p.Y + 1e-8));
        }
        return points;
    }

}
