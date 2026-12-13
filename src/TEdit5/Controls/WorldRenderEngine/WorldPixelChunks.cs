using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using TEdit.Common;
using TEdit.Terraria;
using TEdit.Render;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Inspect;

namespace TEdit5.Controls.WorldRenderEngine;

// The low-zoom layer is a MonoGame texture per visible chunk. Keep one reusable
// upload buffer instead of retaining a CPU bitmap for each GPU texture.
internal sealed class WorldPixelChunks(GraphicsDevice device, DocumentViewModel doc, bool allowFilter = true) : IDisposable
{
    private const int Size = 128;
    private readonly Dictionary<(int X, int Y), Texture2D> _cache = new();
    private readonly Color[] _pixels = new Color[Size * Size];
    private bool _overlay;
    private PixelMap.Palette? _palette;

    public void Invalidate(Rectangle dirty)
    {
        foreach (var pair in _cache)
        {
            var area = new Rectangle(pair.Key.X * Size, pair.Key.Y * Size, Size, Size);
            if (!area.Intersects(dirty)) continue;
            pair.Value.Dispose();
            _cache.Remove(pair.Key);
        }
    }

    public void Draw(SpriteBatch batch, float left, float top, float zoom, bool overlay)
    {
        var world = doc.World;
        var filter = allowFilter && doc.Inspection.IsFilterEnabled ? doc.Inspection.Filter : null;
        if (overlay && filter == null) return;
        var palette = overlay ? null : WorldPalettes.Get(doc.Layers.ColorMode);
        if (_overlay != overlay || !ReferenceEquals(_palette, palette))
        {
            Dispose();
            _overlay = overlay;
            _palette = palette;
        }
        var vp = device.Viewport;
        int x0 = Math.Max(0, (int)MathF.Floor(left / Size));
        int y0 = Math.Max(0, (int)MathF.Floor(top / Size));
        int x1 = Math.Min(world.TilesWide, (int)MathF.Ceiling(left + vp.Width / zoom));
        int y1 = Math.Min(world.TilesHigh, (int)MathF.Ceiling(top + vp.Height / zoom));
        for (int cy = y0; cy * Size < y1; cy++)
        for (int cx = x0; cx * Size < x1; cx++)
        {
            int x = cx * Size, y = cy * Size;
            int w = Math.Min(Size, world.TilesWide - x), h = Math.Min(Size, world.TilesHigh - y);
            if (!_cache.TryGetValue((cx, cy), out var chunk))
            {
                Fill(x, y, w, h, filter);
                chunk = new Texture2D(device, w, h);
                _cache.Add((cx, cy), chunk);
                chunk.SetData(_pixels, 0, w * h);
            }

            int px = (int)MathF.Round((x - left) * zoom), py = (int)MathF.Round((y - top) * zoom);
            int right = (int)MathF.Round((x + w - left) * zoom), bottom = (int)MathF.Round((y + h - top) * zoom);
            batch.Draw(chunk, new Rectangle(px, py, right - px, bottom - py), Color.White);
        }
    }

    private void Fill(int x, int y, int width, int height, FilterOptions? filter)
    {
        var world = doc.World;
        for (int j = 0; j < height; j++)
        {
            var background = Background(world, y + j);
            for (int i = 0; i < width; i++)
            {
                var pixel = _overlay ? Color.Transparent :
                    TileColor(world.Tiles[x + i, y + j], background, doc.Layers, _palette);
                if (filter != null && !filter.Query.Matches(world, x + i, y + j))
                {
                    if (filter.Hide)
                    {
                        var argb = filter.BackgroundArgb;
                        pixel = filter.Background switch
                        {
                            // Alpha blending a transparent pixel would leave the hidden sprite visible.
                            FilterBackground.Transparent => _overlay ? DesktopGlWorldRenderBox.ClearColor : Color.Transparent,
                            FilterBackground.Custom => new Color((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb),
                            _ => new Color(background.R, background.G, background.B)
                        };
                    }
                    else
                    {
                        // The textured pass samples this mask in the shared WPF effect.
                        if (_overlay) pixel = Color.White;
                        else
                        {
                            int lum = (int)(pixel.R * .299 + pixel.G * .587 + pixel.B * .114);
                            var gray = Color.Lerp(pixel, new Color(lum, lum, lum), (float)filter.Desaturate);
                            pixel = Color.Lerp(gray, Color.Black, (float)filter.Darken);
                        }
                    }
                }
                _pixels[j * width + i] = pixel;
            }
        }
    }

    internal static TEditColor Background(World world, int y) =>
        WorldConfiguration.GlobalColors[y < 80 ? "Space" : y > world.TilesHigh - 192 ? "Hell" :
            y > world.RockLevel ? "Rock" : y > world.GroundLevel ? "Earth" : "Sky"];

    internal static Color TileColor(Tile tile, TEditColor background, LayerSettings? layers = null,
        PixelMap.Palette? palette = null)
    {
        return PixelMap.GetTileColor(tile, new Color(background.R, background.G, background.B),
            layers?.ShowWalls ?? true, layers?.ShowTiles ?? true, layers?.ShowLiquid ?? true,
            layers?.ShowRedWires ?? true, layers?.ShowBlueWires ?? true, layers?.ShowGreenWires ?? true,
            layers?.ShowYellowWires ?? true, layers?.ShowCoatings ?? true, palette: palette);
    }

    public void Dispose()
    {
        foreach (var texture in _cache.Values) texture.Dispose();
        _cache.Clear();
    }
}
