using System;
using System.Collections.Generic;
using SkiaSharp;

namespace Microsoft.Xna.Framework.Graphics;

// SpriteBatch over Skia. A naive port would issue one GPU draw per texture change, and neighbouring
// tiles rarely share a sheet. End() instead moves a sprite into the newest earlier batch that has the same
// texture, provided no later batch touches the same part of the screen. Visible order is unchanged.
public sealed class SpriteBatch : IDisposable
{
    private const int CellShift = 5;        // 32-pixel cells for the overlap test.
    private const int MaxQuads = 16383;     // 16-bit indices.

    private struct Sprite
    {
        public Texture2D Texture;
        public float X0, Y0, X1, Y1, X2, Y2, X3, Y3, U0, V0, U1, V1, Depth;
        public Color Tint;
    }

    private sealed class Batch
    {
        public Texture2D Texture = null!;
        public Color Tint;
        public int Count;
        public int First = -1, Last = -1;
    }

    private Sprite[] _sprites;
    private int[] _next, _order = [];
    private int _count;
    private readonly List<Batch> _batches = [];
    private int _used;
    private readonly Dictionary<(Texture2D, uint), int> _latest = [];
    private int[] _cells = [];
    private readonly SKPaint _paint = new() { IsAntialias = false, IsDither = false };
    private bool _begun;
    private SpriteSortMode _sort;
    private BlendState _blend = BlendState.AlphaBlend;
    private Effect? _effect;

    public GraphicsDevice GraphicsDevice { get; }

    public SpriteBatch(GraphicsDevice device, int capacity = 256)
    {
        GraphicsDevice = device;
        _sprites = new Sprite[capacity];
        _next = new int[capacity];
    }

    public void Begin(SpriteSortMode sortMode = SpriteSortMode.Deferred, BlendState? blendState = null,
        SamplerState? samplerState = null, DepthStencilState? depthStencilState = null,
        RasterizerState? rasterizerState = null, Effect? effect = null)
    {
        if (_begun) throw new InvalidOperationException("Begin was called twice.");
        if (sortMode is not (SpriteSortMode.Deferred or SpriteSortMode.BackToFront))
            throw new NotSupportedException(sortMode.ToString());
        _begun = true;
        _count = 0;
        _sort = sortMode;
        _blend = blendState ?? BlendState.AlphaBlend;
        _effect = effect;
    }

    public void Draw(Texture2D texture, Rectangle destination, Color color) => Draw(texture, destination, null, color);

    public void Draw(Texture2D texture, Rectangle destination, Rectangle? source, Color color) =>
        Draw(texture, destination, source, color, 0, Vector2.Zero, SpriteEffects.None, 0);

    public void Draw(Texture2D texture, Rectangle destination, Rectangle? source, Color color, float rotation,
        Vector2 origin, SpriteEffects effects, float layerDepth)
    {
        var src = source ?? texture.Bounds;
        float sx = src.Width == 0 ? 0 : destination.Width / (float)src.Width;
        float sy = src.Height == 0 ? 0 : destination.Height / (float)src.Height;
        Add(texture, destination.X, destination.Y, destination.Width, destination.Height,
            origin.X * sx, origin.Y * sy, src, color, rotation, effects, layerDepth);
    }

    public void Draw(Texture2D texture, Vector2 position, Color color) => Draw(texture, position, null, color);

    public void Draw(Texture2D texture, Vector2 position, Rectangle? source, Color color) =>
        Draw(texture, position, source, color, 0, Vector2.Zero, 1, SpriteEffects.None, 0);

    public void Draw(Texture2D texture, Vector2 position, Rectangle? source, Color color, float rotation,
        Vector2 origin, float scale, SpriteEffects effects, float layerDepth) =>
        Draw(texture, position, source, color, rotation, origin, new Vector2(scale), effects, layerDepth);

    public void Draw(Texture2D texture, Vector2 position, Rectangle? source, Color color, float rotation,
        Vector2 origin, Vector2 scale, SpriteEffects effects, float layerDepth)
    {
        var src = source ?? texture.Bounds;
        Add(texture, position.X, position.Y, src.Width * scale.X, src.Height * scale.Y,
            origin.X * scale.X, origin.Y * scale.Y, src, color, rotation, effects, layerDepth);
    }

    private void Add(Texture2D texture, float x, float y, float width, float height, float originX, float originY,
        Rectangle source, Color color, float rotation, SpriteEffects effects, float depth)
    {
        ArgumentNullException.ThrowIfNull(texture);
        if (!_begun) throw new InvalidOperationException("Begin must be called first.");
        if (_count == _sprites.Length)
        {
            Array.Resize(ref _sprites, _count * 2);
            Array.Resize(ref _next, _count * 2);
        }
        ref var s = ref _sprites[_count++];
        s.Texture = texture;
        s.Tint = color;
        s.Depth = depth;
        float left = -originX, top = -originY, right = left + width, bottom = top + height;
        if (rotation == 0)
        {
            s.X0 = s.X3 = x + left;
            s.X1 = s.X2 = x + right;
            s.Y0 = s.Y1 = y + top;
            s.Y2 = s.Y3 = y + bottom;
        }
        else
        {
            var (sin, cos) = MathF.SinCos(rotation);
            (s.X0, s.Y0) = (x + left * cos - top * sin, y + left * sin + top * cos);
            (s.X1, s.Y1) = (x + right * cos - top * sin, y + right * sin + top * cos);
            (s.X2, s.Y2) = (x + right * cos - bottom * sin, y + right * sin + bottom * cos);
            (s.X3, s.Y3) = (x + left * cos - bottom * sin, y + left * sin + bottom * cos);
        }
        s.U0 = source.X;
        s.U1 = source.X + source.Width;
        s.V0 = source.Y;
        s.V1 = source.Y + source.Height;
        if ((effects & SpriteEffects.FlipHorizontally) != 0) (s.U0, s.U1) = (s.U1, s.U0);
        if ((effects & SpriteEffects.FlipVertically) != 0) (s.V0, s.V1) = (s.V1, s.V0);
    }

    public void End()
    {
        if (!_begun) throw new InvalidOperationException("Begin must be called first.");
        _begun = false;
        if (_count == 0) return;
        GraphicsDevice.Metrics.SpriteCount += _count;
        try
        {
            Group();
            var canvas = GraphicsDevice.Canvas;
            for (int i = 0; i < _used; i++) Submit(canvas, _batches[i]);
        }
        finally
        {
            Array.Clear(_sprites, 0, _count); // Do not keep disposed textures alive.
            for (int i = 0; i < _used; i++) _batches[i].Texture = null!;
            _latest.Clear();
            _count = _used = 0;
        }
    }

    // Vertex colors cannot hold a premultiplied tint whose color exceeds its alpha, and effects read the
    // tint as a uniform. Such sprites only share a batch with the same tint.
    private bool Uniform(Color tint) => _effect != null || (!IsAdditive && IsBright(tint));
    private bool IsAdditive => _blend.ColorSourceBlend == Blend.One && _blend.ColorDestinationBlend == Blend.One;
    private static bool IsBright(Color c) => c.R > c.A || c.G > c.A || c.B > c.A;

    private void Group()
    {
        if (_order.Length < _count) _order = new int[_sprites.Length];
        for (int i = 0; i < _count; i++) _order[i] = i;
        if (_sort == SpriteSortMode.BackToFront)
            Array.Sort(_order, 0, _count, Comparer<int>.Create((a, b) =>
            {
                int order = _sprites[b].Depth.CompareTo(_sprites[a].Depth);
                return order != 0 ? order : a.CompareTo(b);
            }));

        var viewport = GraphicsDevice.Viewport;
        int columns = (viewport.Width >> CellShift) + 1, rows = (viewport.Height >> CellShift) + 1;
        if (_cells.Length < columns * rows) _cells = new int[columns * rows];
        Array.Fill(_cells, -1, 0, columns * rows);

        for (int n = 0; n < _count; n++)
        {
            int index = _order[n];
            ref var s = ref _sprites[index];
            float left = MathF.Min(MathF.Min(s.X0, s.X1), MathF.Min(s.X2, s.X3));
            float right = MathF.Max(MathF.Max(s.X0, s.X1), MathF.Max(s.X2, s.X3));
            float top = MathF.Min(MathF.Min(s.Y0, s.Y1), MathF.Min(s.Y2, s.Y3));
            float bottom = MathF.Max(MathF.Max(s.Y0, s.Y1), MathF.Max(s.Y2, s.Y3));
            if (!(right > 0 && bottom > 0 && left < viewport.Width && top < viewport.Height)) continue;
            int c0 = Math.Max(0, (int)left) >> CellShift, c1 = Math.Min(viewport.Width - 1, (int)right) >> CellShift;
            int r0 = Math.Max(0, (int)top) >> CellShift, r1 = Math.Min(viewport.Height - 1, (int)bottom) >> CellShift;
            int newest = -1;
            for (int r = r0; r <= r1; r++)
            for (int c = c0; c <= c1; c++)
                newest = Math.Max(newest, _cells[r * columns + c]);

            var key = (s.Texture, Uniform(s.Tint) ? s.Tint.PackedValue : 0);
            if (!_latest.TryGetValue(key, out int slot) || slot < newest || _batches[slot].Count >= MaxQuads)
            {
                slot = _used++;
                if (slot == _batches.Count) _batches.Add(new Batch());
                var fresh = _batches[slot];
                fresh.Texture = s.Texture;
                fresh.Tint = s.Tint;
                fresh.Count = 0;
                fresh.First = fresh.Last = -1;
                _latest[key] = slot;
            }
            var batch = _batches[slot];
            if (batch.Last < 0) batch.First = index;
            else _next[batch.Last] = index;
            _next[index] = -1;
            batch.Last = index;
            batch.Count++;
            for (int r = r0; r <= r1; r++)
            for (int c = c0; c <= c1; c++)
                _cells[r * columns + c] = slot;
        }
    }

    private void Submit(SKCanvas canvas, Batch batch)
    {
        GraphicsDevice.Metrics.DrawCount++;
        if (_effect is { UsesViewport: true })
        {
            for (int i = batch.First; i >= 0; i = _next[i]) SubmitViewport(canvas, _effect, _sprites[i]);
            return;
        }
        var positions = new SKPoint[batch.Count * 4];
        var coordinates = new SKPoint[batch.Count * 4];
        var colors = new SKColor[batch.Count * 4];
        var indices = new ushort[batch.Count * 6];
        bool uniform = Uniform(batch.Tint), additive = IsAdditive;
        int v = 0, n = 0;
        for (int i = batch.First; i >= 0; i = _next[i])
        {
            ref var s = ref _sprites[i];
            positions[v] = new SKPoint(s.X0, s.Y0);
            positions[v + 1] = new SKPoint(s.X1, s.Y1);
            positions[v + 2] = new SKPoint(s.X2, s.Y2);
            positions[v + 3] = new SKPoint(s.X3, s.Y3);
            coordinates[v] = new SKPoint(s.U0, s.V0);
            coordinates[v + 1] = new SKPoint(s.U1, s.V0);
            coordinates[v + 2] = new SKPoint(s.U1, s.V1);
            coordinates[v + 3] = new SKPoint(s.U0, s.V1);
            var color = uniform ? SKColors.White : additive ? new SKColor(s.Tint.R, s.Tint.G, s.Tint.B) : Straight(s.Tint);
            colors[v] = colors[v + 1] = colors[v + 2] = colors[v + 3] = color;
            indices[n] = (ushort)v;
            indices[n + 1] = (ushort)(v + 1);
            indices[n + 2] = indices[n + 3] = (ushort)(v + 2);
            indices[n + 4] = (ushort)(v + 3);
            indices[n + 5] = (ushort)v;
            v += 4;
            n += 6;
        }

        var mode = additive ? SKBlendMode.Plus : _blend.ColorDestinationBlend == Blend.Zero ? SKBlendMode.Src : SKBlendMode.SrcOver;
        if (_effect != null)
        {
            using var shader = _effect.Apply(batch.Texture.Shader, batch.Tint);
            Paint(colors, shader, mode);
        }
        else if (uniform)
        {
            // S + D * (1 - Sa) with S brighter than its alpha: fade the destination, then add the color.
            var t = batch.Tint;
            Array.Fill(colors, new SKColor(255, 255, 255, t.A));
            Paint(colors, batch.Texture.Shader, SKBlendMode.DstOut);
            Array.Fill(colors, new SKColor(t.R, t.G, t.B));
            Paint(colors, batch.Texture.Shader, SKBlendMode.Plus);
        }
        else Paint(colors, batch.Texture.Shader, mode);

        void Paint(SKColor[] tints, SKShader shader, SKBlendMode blend)
        {
            using var vertices = SKVertices.CreateCopy(SKVertexMode.Triangles, positions, coordinates, tints, indices);
            _paint.Shader = shader;
            _paint.BlendMode = blend;
            canvas.DrawVertices(vertices, SKBlendMode.Modulate, _paint);
            _paint.Shader = null;
        }
    }

    // The map assumes an unrotated sprite, which is all the shared renderer draws with such an effect.
    private void SubmitViewport(SKCanvas canvas, Effect effect, in Sprite s)
    {
        if (s.X0 != s.X3 || s.X1 == s.X0 || s.Y2 == s.Y0) return;
        float sx = (s.U1 - s.U0) / (s.X1 - s.X0), sy = (s.V1 - s.V0) / (s.Y2 - s.Y0);
        using var shader = effect.Apply(s.Texture.Shader, s.Tint, [sx, sy, s.U0 - s.X0 * sx, s.V0 - s.Y0 * sy]);
        _paint.Shader = shader;
        _paint.BlendMode = _blend.ColorDestinationBlend == Blend.Zero ? SKBlendMode.Src : SKBlendMode.SrcOver;
        canvas.DrawRect(new SKRect(s.X0, s.Y0, s.X2, s.Y2), _paint);
        _paint.Shader = null;
    }

    // XNA tints are premultiplied. Skia premultiplies vertex colors itself.
    private static SKColor Straight(Color c) => c.A switch
    {
        255 => new SKColor(c.R, c.G, c.B),
        0 => SKColors.Transparent,
        _ => new SKColor(Divide(c.R, c.A), Divide(c.G, c.A), Divide(c.B, c.A), c.A)
    };

    private static byte Divide(byte value, byte alpha) => (byte)Math.Min(255, (value * 255 + alpha / 2) / alpha);

    public void Dispose() => _paint.Dispose();
}
