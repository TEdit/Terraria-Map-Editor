using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using TEdit.Render;
using TEdit.Terraria;
using TEdit5.ViewModels.Tools;

namespace TEdit5.Controls.WorldRenderEngine;

// Keep paste pixels in buffer coordinates so dragging can reuse the same GPU tiles.
// Only the visible portion is resident, even when the clipboard holds a whole world.
internal sealed class PastePreview : IDisposable
{
    private const int Size = 256;
    private readonly Dictionary<Point, Texture2D> _tiles = new();
    private readonly Color[] _pixels = new Color[Size * Size];
    private int _step;
    private bool _dirty = true;
    private TEdit.Editor.SelectionRegion? _region;

    public void Invalidate() => _dirty = true;

    public void Draw(SpriteBatch batch, World world, PasteViewModel paste, float left, float top,
        float zoom, int x0, int y0, int x1, int y1)
    {
        int step = Math.Max(1, (int)(1 / zoom));
        if (_dirty || step != _step)
        {
            Dispose();
            _region = paste.PreviewRegion();
            _step = step;
            _dirty = false;
        }
        int stride = Size * step;
        int X(int col) => (int)MathF.Round((paste.X + col - left) * zoom);
        int Y(int row) => (int)MathF.Round((paste.Y + row - top) * zoom);
        int firstX = Math.Max(0, x0 - paste.X) / stride, firstY = Math.Max(0, y0 - paste.Y) / stride;
        int endX = Math.Min(paste.Width, x1 - paste.X), endY = Math.Min(paste.Height, y1 - paste.Y);
        foreach (var (key, tile) in _tiles)
        {
            if (key.X >= firstX && key.Y >= firstY && key.X * stride < endX && key.Y * stride < endY) continue;
            tile.Dispose();
            _tiles.Remove(key);
        }
        for (int cy = firstY; cy * stride < endY; cy++)
        for (int cx = firstX; cx * stride < endX; cx++)
        {
            int x = cx * stride, y = cy * stride;
            int w = Math.Min(stride, paste.Width - x), h = Math.Min(stride, paste.Height - y);
            var key = new Point(cx, cy);
            if (!_tiles.TryGetValue(key, out var texture))
            {
                int n = 0;
                for (int j = 0; j < h; j += step)
                for (int i = 0; i < w; i += step)
                    _pixels[n++] = Sample(world, paste, x + i, y + j);
                texture = new Texture2D(batch.GraphicsDevice, (w + step - 1) / step, (h + step - 1) / step);
                _tiles.Add(key, texture);
                texture.SetData(_pixels, 0, n);
            }
            int visibleW = Math.Min(w, world.TilesWide - paste.X - x);
            int visibleH = Math.Min(h, world.TilesHigh - paste.Y - y);
            var source = new Rectangle(0, 0, (visibleW + step - 1) / step, (visibleH + step - 1) / step);
            batch.Draw(texture, new Rectangle(X(x), Y(y), X(x + visibleW) - X(x), Y(y + visibleH) - Y(y)), source, Color.White);
        }
    }

    private Color Sample(World world, PasteViewModel paste, int x, int y)
    {
        var options = paste.Options;
        int wx = paste.X + x, wy = paste.Y + y;
        if (_region?.Contains(x, y) == false) return Color.Transparent;
        if (!options.PasteOverTiles && (!world.ValidTileLocation(wx, wy) || !world.Tiles[wx, wy].IsEmpty))
            return Color.Transparent;
        var size = paste.Buffer.Size;
        int sx = (int)((long)x * size.X / paste.Width), sy = (int)((long)y * size.Y / paste.Height);
        if (paste.Buffer.Coverage?.Contains(sx, sy) == false) return Color.Transparent;
        var tile = paste.Buffer.Tiles[sx, sy];
        if (paste.Materials is { } mapping)
        {
            if (!mapping.MapTile(ref tile)) tile.ClearTile();
            if (!mapping.MapWall(ref tile)) tile.Wall = 0;
        }
        bool framed = WorldConfiguration.GetTileProperties(tile.Type).IsFramed;
        if (framed && (size.X != paste.Width || size.Y != paste.Height)) tile.ClearTile();
        if (tile.IsEmpty && !options.PasteEmpty) return Color.Transparent;
        if (!(framed ? options.PasteSprites : options.PasteTiles)) tile.IsActive = false;
        if (!options.PasteWalls) tile.Wall = 0;
        if (!options.PasteLiquids) tile.LiquidAmount = 0;
        if (!options.PasteWires) tile.WireRed = tile.WireGreen = tile.WireBlue = tile.WireYellow = false;
        return PixelMap.GetTileColor(tile, Color.Transparent);
    }

    public void Dispose()
    {
        foreach (var tile in _tiles.Values) tile.Dispose();
        _tiles.Clear();
    }
}
