using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using TEdit.Geometry;

namespace TEdit.Editor;

public enum SelectionCombine { Replace, Add, Subtract, Intersect, Xor }

/// <summary>Immutable set of world tiles. Solid rectangles need no mask.</summary>
public sealed class SelectionRegion
{
    public static SelectionRegion Empty { get; } = new(default, 0);

    public RectangleInt32 Bounds { get; }
    public int Count { get; }
    public bool IsRectangle => Count > 0 && _mask == null;

    private readonly BitArray _mask;

    private SelectionRegion(RectangleInt32 bounds, int count, BitArray mask = null)
    {
        Bounds = bounds;
        Count = count;
        _mask = mask;
    }

    internal bool SameCells(SelectionRegion other)
    {
        if (Count != other.Count || Bounds != other.Bounds) return false;
        if (_mask == other._mask) return true;
        if (_mask == null || other._mask == null) return false;
        return CollectionsMarshal.AsBytes(_mask).SequenceEqual(CollectionsMarshal.AsBytes(other._mask));
    }

    // Equal bounds give both packed masks the same row stride. Compare the bytes touching
    // each clipped row. A change in a shared edge byte can invalidate one extra chunk.
    internal bool MayDifferIn(SelectionRegion other, RectangleInt32 clip)
    {
        if (Bounds != other.Bounds) return true;
        if (_mask == other._mask) return false;
        if (_mask == null || other._mask == null) return true;
        var area = RectangleInt32.Intersect(Bounds, clip);
        var before = CollectionsMarshal.AsBytes(_mask);
        var after = CollectionsMarshal.AsBytes(other._mask);
        for (int y = area.Top; y < area.Bottom; y++)
        {
            int start = (y - Bounds.Y) * Bounds.Width + area.Left - Bounds.Left;
            int first = start / 8, last = (start + area.Width - 1) / 8;
            if (!before.Slice(first, last - first + 1).SequenceEqual(after.Slice(first, last - first + 1)))
                return true;
        }
        return false;
    }

    public bool Contains(int x, int y) => Bounds.Contains(x, y)
        && (_mask == null || _mask[(y - Bounds.Y) * Bounds.Width + x - Bounds.X]);

    /// <summary>Maximal horizontal runs in row-major order inside the clip.</summary>
    public IEnumerable<(int X, int Y, int Width)> Runs(RectangleInt32 clip)
    {
        var area = RectangleInt32.Intersect(Bounds, clip);
        if (area.Width <= 0) yield break;

        for (int y = area.Top; y < area.Bottom; y++)
        {
            if (_mask == null)
            {
                yield return (area.Left, y, area.Width);
                continue;
            }

            int row = (y - Bounds.Y) * Bounds.Width - Bounds.X;
            int x = area.Left;
            while (x < area.Right)
            {
                while (x < area.Right && !_mask[row + x]) x++;
                int start = x;
                while (x < area.Right && _mask[row + x]) x++;
                if (x > start) yield return (start, y, x - start);
            }
        }
    }

    public static SelectionRegion Rectangle(RectangleInt32 area) =>
        area.Width <= 0 || area.Height <= 0 ? Empty : new(area, checked(area.Width * area.Height));

    public static SelectionRegion Ellipse(RectangleInt32 area)
    {
        if (area.Width <= 0 || area.Height <= 0) return Empty;
        var result = new Builder(area);
        foreach (var p in Fill.FillEllipseBySizeCentered(area.Center, area.Size))
            result.Add(p.X, p.Y);
        return result.Build();
    }

    private static RectangleInt32 PathBounds(IReadOnlyList<Vector2Int32> points, int radius, RectangleInt32 clip)
    {
        if (points.Count == 0) return default;
        var area = new RectangleInt32(points[0], Vector2Int32.One);
        for (int i = 1; i < points.Count; i++)
            area = RectangleInt32.Union(area, new RectangleInt32(points[i], Vector2Int32.One));

        area.Inflate(radius, radius);
        return RectangleInt32.Intersect(area, clip);
    }

    /// <summary>Even-odd fill, including the outline and the implicit closing edge.</summary>
    public static SelectionRegion Polygon(IReadOnlyList<Vector2Int32> points, RectangleInt32 clip)
    {
        if (points.Count < 3) return Empty;
        var area = PathBounds(points, 0, clip);
        if (area.Width <= 0 || area.Height <= 0) return Empty;
        var result = new Builder(area);
        var vertices = points as IList<Vector2Int32> ?? new List<Vector2Int32>(points);
        foreach (var p in Fill.FillPolygon(vertices, area)) result.Add(p.X, p.Y);

        // The scanline fill omits horizontal edges at local minima.
        for (int i = 0; i < points.Count; i++)
            foreach (var p in Shape.DrawLineThin(points[i], points[(i + 1) % points.Count]))
                if (area.Contains(p)) result.Add(p.X, p.Y);

        return result.Build();
    }

    // Accumulate the union before painting. Overlapping stamps never erase the previous edge.
    internal static SelectionRegion BrushOutline(IReadOnlyList<Vector2Int32> points, BrushSettings brush, RectangleInt32 clip, bool closed = true)
    {
        var stamp = new List<Vector2Int32>();
        brush.StampOffsets(default, stamp);
        if (stamp.Count == 0) return Empty;
        int radius = 0;
        foreach (var p in stamp) radius = Math.Max(radius, Math.Max(Math.Abs(p.X), Math.Abs(p.Y)));
        var area = PathBounds(points, radius, clip);
        if (area.Width <= 0 || area.Height <= 0) return Empty;
        var result = new Builder(area);
        // Only visit the leading edge of a wide tip after the first sample.
        var tip = new HashSet<Vector2Int32>(stamp);
        var leading = new Dictionary<Vector2Int32, List<Vector2Int32>>();
        Vector2Int32? previous = null;
        int segments = closed ? points.Count : points.Count - 1;
        for (int i = 0; i < segments; i++)
        foreach (var center in Shape.DrawLineThin(points[i], points[(i + 1) % points.Count]))
        {
            if (previous == center) continue;
            var offsets = stamp;
            if (previous is { } last && stamp.Count > 16)
            {
                var step = center - last;
                if (!leading.TryGetValue(step, out offsets))
                {
                    offsets = stamp.FindAll(p => !tip.Contains(p + step));
                    leading.Add(step, offsets);
                }
            }
            foreach (var offset in offsets)
            {
                var p = center + offset;
                if (area.Contains(p)) result.Add(p.X, p.Y);
            }
            previous = center;
        }
        return result.Build();
    }

    /// <summary>Stamp a round brush along each segment, including both endpoints.</summary>
    public static SelectionRegion Stroke(IReadOnlyList<Vector2Int32> points, int radius, RectangleInt32 clip)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(radius);
        var area = PathBounds(points, radius, clip);
        if (area.Width <= 0 || area.Height <= 0) return Empty;
        var result = new Builder(area);
        for (int i = 0; i < points.Count; i++)
        {
            foreach (var p in Shape.DrawLineThin(points[Math.Max(0, i - 1)], points[i]))
            {
                for (int y = Math.Max(p.Y - radius, area.Top); y <= p.Y + radius && y < area.Bottom; y++)
                {
                    int dy = y - p.Y;
                    int span = (int)Math.Sqrt((long)radius * radius - (long)dy * dy);
                    for (int x = Math.Max(p.X - span, area.Left); x <= p.X + span && x < area.Right; x++)
                        result.Add(x, y);
                }
            }
        }
        return result.Build();
    }

    public static SelectionRegion FromPredicate(RectangleInt32 area, Func<int, int, bool> match)
    {
        if (area.Width <= 0 || area.Height <= 0) return Empty;
        var result = new Builder(area);
        for (int y = area.Top; y < area.Bottom; y++)
            for (int x = area.Left; x < area.Right; x++)
                if (match(x, y)) result.Add(x, y);
        return result.Build();
    }

    public static SelectionRegion Wand(RectangleInt32 area, Vector2Int32 seed, Func<int, int, bool> match, bool contiguous)
    {
        if (!area.Contains(seed)) return Empty;
        if (!contiguous) return FromPredicate(area, match);

        var result = new Builder(area);
        var queue = new Queue<Vector2Int32>();
        Visit(seed.X, seed.Y);
        while (queue.TryDequeue(out var p))
        {
            Visit(p.X - 1, p.Y);
            Visit(p.X + 1, p.Y);
            Visit(p.X, p.Y - 1);
            Visit(p.X, p.Y + 1);
        }
        return result.Build();

        void Visit(int x, int y)
        {
            if (area.Contains(x, y) && !result.Contains(x, y) && match(x, y))
            {
                result.Add(x, y);
                queue.Enqueue(new(x, y));
            }
        }
    }

    public SelectionRegion Combine(SelectionRegion other, SelectionCombine mode)
    {
        if (mode == SelectionCombine.Replace) return other;
        if (Count == 0) return mode is SelectionCombine.Add or SelectionCombine.Xor ? other : Empty;
        if (other.Count == 0) return mode == SelectionCombine.Intersect ? Empty : this;

        var overlap = RectangleInt32.Intersect(Bounds, other.Bounds);
        switch (mode)
        {
            case SelectionCombine.Add:
                if (IsRectangle && Bounds.Contains(other.Bounds)) return this;
                if (other.IsRectangle && other.Bounds.Contains(Bounds)) return other;
                break;
            case SelectionCombine.Subtract:
                if (overlap.IsEmpty) return this;
                if (other.IsRectangle && other.Bounds.Contains(Bounds)) return Empty;
                break;
            case SelectionCombine.Intersect:
                if (IsRectangle && other.IsRectangle) return Rectangle(overlap);
                return FromPredicate(overlap, (x, y) => Contains(x, y) && other.Contains(x, y));
            case SelectionCombine.Xor:
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(mode));
        }

        // Keep the larger mask packed and visit only the tiles of the smaller operand.
        if (mode != SelectionCombine.Subtract && other.Bounds.Width * other.Bounds.Height > Bounds.Width * Bounds.Height)
            return other.Combine(this, mode);

        var area = mode == SelectionCombine.Subtract ? Bounds : RectangleInt32.Union(Bounds, other.Bounds);
        var bits = CopyMask(_mask, Bounds, area);
        int count = Count;
        bool trim = false;
        foreach (var (x, y, width) in other.Runs(area))
        {
            int index = (y - area.Y) * area.Width + x - area.X;
            for (int i = 0; i < width; i++, index++)
            {
                bool selected = bits[index];
                if (mode == SelectionCombine.Add && selected) continue;
                if (mode == SelectionCombine.Subtract && !selected) continue;
                bits[index] = !selected;
                count += selected ? -1 : 1;
                if (selected && (x + i == area.Left || x + i == area.Right - 1 || y == area.Top || y == area.Bottom - 1))
                    trim = true;
            }
        }

        if (count == 0) return Empty;
        if (count == bits.Length) return Rectangle(area);
        if (count == Count && mode != SelectionCombine.Xor) return this;
        var result = new SelectionRegion(area, count, bits);
        return trim ? result.Trim() : result;
    }

    private SelectionRegion Trim()
    {
        int left = Bounds.Left, right = Bounds.Right, top = Bounds.Top, bottom = Bounds.Bottom;
        while (!HasRow(top)) top++;
        while (!HasRow(bottom - 1)) bottom--;
        while (!HasColumn(left)) left++;
        while (!HasColumn(right - 1)) right--;
        var area = new RectangleInt32(left, top, right - left, bottom - top);
        if (area == Bounds) return this;
        if (Count == area.Width * area.Height) return Rectangle(area);
        return new(area, Count, CopyMask(_mask, Bounds, area));

        bool HasRow(int y)
        {
            for (int x = left; x < right; x++)
                if (Contains(x, y)) return true;
            return false;
        }

        bool HasColumn(int x)
        {
            for (int y = top; y < bottom; y++)
                if (Contains(x, y)) return true;
            return false;
        }
    }

    // A change in row stride can shift each row by a different number of bits.
    private static BitArray CopyMask(BitArray mask, RectangleInt32 source, RectangleInt32 target)
    {
        int size = checked(target.Width * target.Height);
        if (source == target) return mask == null ? new BitArray(size, true) : new BitArray(mask);

        var result = new BitArray(size);
        var src = mask == null ? default : CollectionsMarshal.AsBytes(mask);
        var dest = CollectionsMarshal.AsBytes(result);
        var overlap = RectangleInt32.Intersect(source, target);
        for (int y = overlap.Top; y < overlap.Bottom; y++)
        {
            int read = (y - source.Top) * source.Width + overlap.Left - source.Left;
            int write = (y - target.Top) * target.Width + overlap.Left - target.Left;
            int end = write + overlap.Width;
            // Copy partial bytes at each end without touching neighboring rows.
            for (; write < end && (write & 7) != 0; write++, read++)
                result[write] = mask == null || mask[read];
            int shift = read & 7;
            int bytes = (end - write) / 8;
            var row = dest.Slice(write / 8, bytes);
            if (mask == null) row.Fill(0xff);
            else if (shift == 0) src.Slice(read / 8, bytes).CopyTo(row);
            else
                for (int i = 0, j = read / 8; i < bytes; i++, j++)
                    row[i] = (byte)((src[j] >> shift) | (src[j + 1] << (8 - shift)));
            for (write += bytes * 8, read += bytes * 8; write < end; write++, read++)
                result[write] = mask == null || mask[read];
        }
        return result;
    }

    public SelectionRegion Translate(int dx, int dy, RectangleInt32 clip)
    {
        if (Count == 0) return Empty;
        var moved = Bounds;
        moved.Offset(dx, dy);
        if (clip.Contains(moved)) return new(moved, Count, _mask);
        var area = RectangleInt32.Intersect(moved, clip);
        return IsRectangle ? Rectangle(area) : FromPredicate(area, (x, y) => Contains(x - dx, y - dy));
    }

    /// <summary>Sample the source at the center of each destination tile.</summary>
    public SelectionRegion Resize(RectangleInt32 target)
    {
        if (Count == 0 || target == Bounds) return this;
        if (IsRectangle) return Rectangle(target);
        return FromPredicate(target, (x, y) => Contains(
            Bounds.X + (int)((2L * (x - target.X) + 1) * Bounds.Width / (2L * target.Width)),
            Bounds.Y + (int)((2L * (y - target.Y) + 1) * Bounds.Height / (2L * target.Height))));
    }

    /// <summary>Grow or shrink with a square neighborhood, clipping only the result.</summary>
    public SelectionRegion Inflate(int amount, RectangleInt32 clip)
    {
        if (Count == 0) return Empty;
        if (amount == 0) return Translate(0, 0, clip);
        var area = Bounds;
        area.Inflate(amount, amount);
        area = RectangleInt32.Intersect(area, clip);
        if (IsRectangle || area.Width <= 0 || area.Height <= 0) return Rectangle(area);

        // Two sliding windows keep the cost linear in the area even for large radii.
        int radius = Math.Abs(amount);
        int required = amount > 0 ? 1 : 2 * radius + 1;
        var rows = new BitArray(checked(area.Width * Bounds.Height));
        for (int y = Bounds.Top; y < Bounds.Bottom; y++)
        {
            int count = 0;
            for (int x = area.Left - radius; x < area.Right + radius; x++)
            {
                if (Contains(x, y)) count++;
                if (x > area.Left + radius && Contains(x - 2 * radius - 1, y)) count--;
                if (x >= area.Left + radius && count >= required)
                    rows[(y - Bounds.Y) * area.Width + x - radius - area.X] = true;
            }
        }

        var result = new Builder(area);
        for (int x = area.Left; x < area.Right; x++)
        {
            int count = 0;
            for (int y = area.Top - radius; y < area.Bottom + radius; y++)
            {
                if (InRow(x, y)) count++;
                if (y > area.Top + radius && InRow(x, y - 2 * radius - 1)) count--;
                if (y >= area.Top + radius && count >= required) result.Add(x, y - radius);
            }
        }
        return result.Build();

        bool InRow(int x, int y) => y >= Bounds.Top && y < Bounds.Bottom
            && rows[(y - Bounds.Y) * area.Width + x - area.X];
    }

    // Build crops the result and drops solid masks.
    private sealed class Builder(RectangleInt32 area)
    {
        private readonly BitArray _bits = new(checked(area.Width * area.Height));
        private int _left = area.Right, _top = area.Bottom, _right = area.Left, _bottom = area.Top;
        private int _count;

        public bool Contains(int x, int y) => _bits[(y - area.Y) * area.Width + x - area.X];

        public void Add(int x, int y)
        {
            int index = (y - area.Y) * area.Width + x - area.X;
            if (_bits[index]) return;
            _bits[index] = true;
            _count++;
            _left = Math.Min(_left, x);
            _right = Math.Max(_right, x + 1);
            _top = Math.Min(_top, y);
            _bottom = Math.Max(_bottom, y + 1);
        }

        public SelectionRegion Build()
        {
            if (_count == 0) return Empty;

            var bounds = new RectangleInt32(_left, _top, _right - _left, _bottom - _top);
            int size = bounds.Width * bounds.Height;
            if (_count == size) return Rectangle(bounds);
            if (bounds == area) return new(bounds, _count, _bits);

            return new(bounds, _count, CopyMask(_bits, area, bounds));
        }
    }
}
