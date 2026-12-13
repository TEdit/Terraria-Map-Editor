using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using TEdit.Terraria;
using TEdit5.Controls.WorldRenderEngine;

namespace TEdit5.RenderSpike;

internal readonly record struct Camera(float X, float Y, int Zoom)
{
    public Camera Pan(float dx, float dy) => new(X + dx / Zoom, Y + dy / Zoom, Zoom);

    public Camera ZoomAt(float x, float y, bool closer)
    {
        int next = Math.Clamp(closer ? Zoom * 2 : Zoom / 2, 4, 64);
        var center = Pan(x, y) with { Zoom = next };
        return center.Pan(-x, -y);
    }
}

internal sealed class Scene(World? world, int tileSize = 8)
{
    public const int Width = 1280, Height = 720, AtlasSize = 32;
    public static readonly Color Background = new(26, 37, 54);
    public Camera Start => world == null ? new(0, 0, tileSize) :
        new(world.TilesWide / 2 - Width / (2 * tileSize), world.TilesHigh / 2 - Height / (2 * tileSize), tileSize);

    public World? World => world;

    // The cheap comparison workload never opens the installed game.
    public static Color[] MakeAtlas()
    {
        var pixels = new Color[AtlasSize * AtlasSize];
        for (int y = 0; y < AtlasSize; y++)
        for (int x = 0; x < AtlasSize; x++)
        {
            int u = x % 16, v = y % 16;
            int light = u == 0 || v == 0 ? 205 : u == 15 || v == 15 ? 155 :
                (u * 37 + v * 13 + x / 16 * 7) % 17 < 3 ? 220 : 255;
            pixels[y * AtlasSize + x] = y >= 16 && x >= 16 && Math.Abs(u - 7) + Math.Abs(v - 7) > 6
                ? Color.Transparent : new Color(light, light, light);
        }
        return pixels;
    }

    public int DrawSynthetic(SpriteBatch batch, Texture2D atlas, Texture2D alternate, Camera camera, int width, int height)
    {
        var (left, top, zoom) = camera;
        int x0 = (int)MathF.Floor(left) - 1, x1 = (int)MathF.Ceiling(left + (float)width / zoom) + 1;
        int y0 = (int)MathF.Floor(top) - 1, y1 = (int)MathF.Ceiling(top + (float)height / zoom) + 1;
        if (world != null)
        {
            x0 = Math.Max(0, x0);
            y0 = Math.Max(0, y0);
            x1 = Math.Min(world.TilesWide, x1);
            y1 = Math.Min(world.TilesHigh, y1);
        }

        int count = 0;
        int dx = 1 - (int)MathF.Round(left * zoom), dy = 1 - (int)MathF.Round(top * zoom);
        batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
            DepthStencilState.None, RasterizerState.CullNone);
        // Wall overhang, solid tiles, then overlays, in painter's order like WorldRenderXna.
        for (int layer = 0; layer < 3; layer++)
        for (int y = y0; y < y1; y++)
        for (int x = x0; x < x1; x++)
        {
            int seed = unchecked(x * 73856093 ^ y * 19349663);
            int px = dx + x * zoom, py = dy + y * zoom;
            if (layer == 0)
            {
                if (world != null && world.Tiles[x, y].Wall == 0) continue;
                var dest = new Rectangle(px - zoom / 2, py - zoom / 2, zoom * 2, zoom * 2);
                batch.Draw(atlas, dest, new Rectangle(0, 16, 16, 16), new Color(63, 82, 101),
                        0f, default, SpriteEffects.None, 0.9f);
            }
            else if (layer == 1)
            {
                Color tint;
                if (world != null)
                {
                    ref var tile = ref world.Tiles[x, y];
                    if (tile.IsEmpty) continue;
                    tint = WorldPixelChunks.TileColor(tile, WorldPixelChunks.Background(world, y));
                }
                else
                {
                    if ((seed & 7) == 0) continue;
                    tint = ((x >> 3) + (y >> 3)) % 3 == 0 ? new Color(67, 159, 144) :
                        new Color(98 + (seed & 31), 130 + (seed & 31), 169);
                }
                var source = new Rectangle((seed & 1) * 16, 0, 16, 16);
                // The second copy isolates texture switch overhead without changing any pixels.
                int material = world == null ? x >> 4 : world.Tiles[x, y].Type;
                var texture = (material & 1) == 0 ? atlas : alternate;
                batch.Draw(texture, new Rectangle(px, py, zoom, zoom), source, tint, 0f, default,
                    (seed & 2) == 0 ? SpriteEffects.None : SpriteEffects.FlipHorizontally, 0.5f);
            }
            else
            {
                if (world == null ? (seed & 31) != 0 : !world.Tiles[x, y].HasWire) continue;
                batch.Draw(atlas, new Vector2(px + zoom / 2, py + zoom / 2), new Rectangle(16, 16, 16, 16),
                    Color.Gold * 0.8f, 0.3f, new Vector2(8, 8), zoom / 12f, SpriteEffects.None, 0.1f);
            }
            count++;
        }
        batch.End();
        return count;
    }
}
