using System;
using System.Collections.Generic;
using SkiaSharp;
using TEdit.Geometry;
using TEdit.Render;
using TEdit.Terraria;
using TEdit.Terraria.DataModel;
using TEdit.Terraria.Objects;
using TEdit5.Controls.WorldRenderEngine;
using TEdit5.ViewModels;

namespace TEdit5.Android.Controls;

internal sealed partial class SkiaTextureAtlas
{
    private enum SurfaceBiome
    {
        Forest, Ocean, Desert, Snow, Jungle, Mushroom, Corruption, Crimson, Hallow
    }

    // Mirrored from src/TEdit/View/WorldRenderXna.Layers.cs (private static int[,] backstyle).
    // Rows (0..9): cave background style; Cols (0..6): surface->underground transition, underground,
    // underground->cavern transition, cavern, cavern->hell transition, hell transition, hell top border.
    private static readonly int[,] Backstyle =
    {
        {66, 67, 68, 69, 128, 125, 185},       // 0: Stone
        {70, 71, 68, 72, 128, 125, 185},       // 1: Gray
        {73, 74, 75, 76, 131, 125, 185},       // 2: Brown
        {77, 78, 79, 80, 134, 125, 185},       // 3: Blue
        {77, 81, 79, 82, 134, 125, 185},       // 4: Blue Alt
        {83, 84, 85, 86, 137, 125, 185},       // 5: Green
        {83, 87, 88, 89, 137, 125, 185},       // 6: Green Alt
        {121, 122, 123, 124, 140, 125, 185},   // 7: Purple
        {153, 147, 148, 149, 150, 125, 185},   // 8: Jungle 0
        {146, 154, 155, 156, 157, 125, 185}    // 9: Jungle 1
    };

    private static readonly HashSet<int> UnderworldSpriteSheets = [1, 6, 7, 8, 13];

    private void DrawDepthBackgrounds(
        SKCanvas canvas, World world, LayerSettings layers,
        float left, float top, float zoom, int minTx, int minTy, int maxTx, int maxTy)
    {
        float x0 = (minTx - left) * zoom;
        float x1 = (maxTx - left) * zoom;
        if (x1 <= x0) return;

        if (!layers.ShowBackgrounds)
        {
            _solidPaint.Color = SKColors.Black;
            canvas.DrawRect(x0, (minTy - top) * zoom, x1 - x0, (maxTy - minTy) * zoom, _solidPaint);
            return;
        }

        int ground = (int)world.GroundLevel;
        int rock = (int)world.RockLevel;
        int hell = Math.Max(rock, world.TilesHigh - 200);

        void Band(int bandTop, int bandBottom, int sampleY)
        {
            int yA = Math.Max(minTy, bandTop);
            int yB = Math.Min(maxTy, bandBottom);
            if (yB <= yA) return;
            var c = WorldPixelChunks.Background(world, sampleY);
            _solidPaint.Color = new SKColor(c.R, c.G, c.B, 255);
            canvas.DrawRect(x0, (yA - top) * zoom, x1 - x0, (yB - yA) * zoom, _solidPaint);
        }

        Band(0, 80, 10);
        Band(80, ground + 1, Math.Min(ground, 100));
        Band(ground + 1, rock + 1, ground + 2);
        Band(rock + 1, hell + 1, rock + 2);
        Band(hell + 1, world.TilesHigh, world.TilesHigh - 10);
    }

    private void DrawSurfaceBackground(
        SKCanvas canvas, World world, LayerSettings layers,
        float left, float top, float zoom, float viewW, float viewH,
        int minTx, int minTy, int maxTx, int maxTy)
    {
        if (minTy >= world.GroundLevel) return;
        float bgAnchorY = ((float)world.GroundLevel - top) * zoom;
        if (bgAnchorY <= 0f) return;

        var bgConfig = WorldConfiguration.BackgroundStyles;
        if (bgConfig == null) return;

        var biome = DetectSurfaceBiome(world, minTx, maxTx, minTy);
        int centerX = Math.Clamp((minTx + maxTx) / 2, 0, Math.Max(0, world.TilesWide - 1));
        var style = GetBiomeBackgroundStyle(bgConfig, world, biome, centerX);
        if (style == null) return;

        float bgScale = ComputeBackgroundScale(bgConfig, style, (int)world.GroundLevel);
        float zoomFactor = zoom / Math.Max(1f, layers.BackgroundScaleZoom);

        canvas.Save();
        canvas.ClipRect(new SKRect(0, 0, viewW, Math.Min(viewH, ((float)world.GroundLevel - top) * zoom)));
        try
        {
            DrawParallaxLayer(canvas, bgConfig, style.SecondaryTextures, 0, 0.15f, bgAnchorY, viewW, bgScale * zoomFactor, left, zoom);
            DrawParallaxLayer(canvas, bgConfig, style.SecondaryTextures, 1, 0.2f, bgAnchorY, viewW, bgScale * zoomFactor, left, zoom);
            DrawParallaxLayer(canvas, bgConfig, style.Textures, 0, 0.4f, bgAnchorY, viewW, bgScale * zoomFactor, left, zoom);
            DrawParallaxLayer(canvas, bgConfig, style.Textures, 1, 0.43f, bgAnchorY, viewW, bgScale * zoomFactor, left, zoom);
            DrawParallaxLayer(canvas, bgConfig, style.Textures, 2, 0.49f, bgAnchorY, viewW, bgScale * zoomFactor, left, zoom);
        }
        finally
        {
            canvas.Restore();
        }
    }

    private void DrawUnderworldBackground(
        SKCanvas canvas, World world, LayerSettings layers,
        float left, float top, float zoom, float viewW, float viewH, int minTy, int maxTy)
    {
        int underworldTop = Math.Max(0, world.TilesHigh - 200);
        if (maxTy <= underworldTop) return;

        var bgConfig = WorldConfiguration.BackgroundStyles;
        if (bgConfig == null || !bgConfig.UnderworldBackgroundById.TryGetValue(world.UnderworldBg, out var style)) return;
        if (style.Textures == null || style.Textures.Length < 5) return;

        float anchorY = (underworldTop - top) * zoom;
        float clipTop = Math.Max(0f, anchorY);
        if (clipTop >= viewH) return;

        canvas.Save();
        canvas.ClipRect(new SKRect(0, clipTop, viewW, viewH));
        try
        {
            for (int layerIndex = 4; layerIndex >= 0; layerIndex--)
            {
                int texIndex = style.Textures[layerIndex];
                var tex = GetUnderworld(texIndex);
                if (tex == null) continue;

                var src = UnderworldSpriteSheets.Contains(texIndex)
                    ? new SKRect(0, 0, tex.Width * 0.5f, tex.Height * 0.5f)
                    : new SKRect(0, 0, tex.Width, tex.Height);

                float scale = 1.3f;
                float offsetY = texIndex switch
                {
                    1 => 175f,
                    2 => 100f,
                    3 => 75f,
                    4 => 0f,
                    6 => -60f,
                    7 => 90f,
                    8 => 90f,
                    9 => -30f,
                    10 => 250f * (layerIndex * 2 + 3),
                    11 => 100f * (layerIndex * 2 + 3),
                    12 or 13 => 20f * (layerIndex * 2 + 3),
                    _ => 0f
                };
                if (texIndex == 4) scale = 0.5f;

                float drawScale = scale * (zoom / Math.Max(1f, layers.BackgroundScaleZoom));
                float bgW = src.Width * drawScale;
                if (bgW < 1f) continue;

                float bgTopY = anchorY + (offsetY / 16f) * zoom;
                float bgBottomY = bgTopY + src.Height * drawScale;
                if (bgBottomY < clipTop || bgTopY > viewH) continue;

                float parallax = 1f / (layerIndex * 2 + 3);
                float offsetX = -left * zoom * parallax;
                float startX = (float)(-Math.IEEERemainder(offsetX, bgW) - bgW * 0.5f);
                int loops = (int)(viewW / bgW) + 3;

                for (int i = 0; i < loops; i++)
                {
                    float x0 = startX + bgW * i;
                    canvas.DrawImage(tex, src, new SKRect(x0, bgTopY, x0 + bgW, bgBottomY), Nearest);
                }
            }
        }
        finally
        {
            canvas.Restore();
        }
    }

    private void DrawUndergroundTileBackgrounds(
        SKCanvas canvas, World world,
        float left, float top, float zoom, int minTx, int minTy, int maxTx, int maxTy)
    {
        int ground = (int)world.GroundLevel;
        int rock = (int)world.RockLevel;
        int hellTrans = world.TilesHigh - 327;
        int hellTop = world.TilesHigh - 200;

        int y0 = Math.Max(ground, minTy);
        int y1 = Math.Min(hellTop, maxTy);
        if (y1 < y0) return;

        int x0 = Math.Max(0, minTx - 1);
        int x1 = Math.Min(world.TilesWide - 1, maxTx + 1);
        int hellBack = world.HellBackStyle;
        float tileScale = zoom / 16f;

        for (int y = y0; y <= y1; y++)
        {
            if (y < 80) continue;
            float dy = (y - top) * zoom;

            for (int x = x0; x <= x1; x++)
            {
                int backX = x <= world.CaveBackX0 ? world.CaveBackStyle0
                    : x <= world.CaveBackX1 ? world.CaveBackStyle1
                    : x <= world.CaveBackX2 ? world.CaveBackStyle2
                    : world.CaveBackStyle3;
                backX = Math.Clamp(backX, 0, 7);

                int texId;
                int srcX = (x % 8) * 16;
                int srcY = 0;

                if (y == ground)
                    texId = Backstyle[backX, 0];
                else if (y > ground && y < rock)
                {
                    texId = Backstyle[backX, 1];
                    srcY = ((y - 1 - ground) % 6) * 16;
                }
                else if (y == rock)
                    texId = Backstyle[backX, 2];
                else if (y > rock && y < hellTrans)
                {
                    texId = Backstyle[backX, 3];
                    srcY = ((y - 1 - rock) % 6) * 16;
                }
                else if (y == hellTrans)
                    texId = Backstyle[backX, 4] + hellBack;
                else if (y > hellTrans && y < hellTop)
                {
                    texId = Backstyle[backX, 5] + hellBack;
                    srcY = ((y - 1 - hellTrans) % 18) * 16;
                }
                else if (y == hellTop)
                    texId = Backstyle[backX, 6] + hellBack;
                else
                    continue;

                var img = GetBackground(texId);
                if (img == null || srcX + 16 > img.Width || srcY + 16 > img.Height) continue;

                GetBatch(100_000 + texId, img).Add(
                    new SKRect(srcX, srcY, srcX + 16, srcY + 16),
                    tileScale,
                    (x - left) * zoom,
                    dy,
                    SKColors.White);
            }
        }
        FlushBatches(canvas);
    }

    private void DrawParallaxLayer(
        SKCanvas canvas, BackgroundStyleConfiguration bgConfig, int[]? textures, int index,
        float parallax, float clipBottom, float viewW, float drawScale, float left, float zoom)
    {
        if (textures == null || index >= textures.Length || textures[index] < 0) return;
        int texId = textures[index];
        var tex = GetBackground(texId);
        if (tex == null) return;

        var src = GetBgSourceRect(bgConfig, texId, tex);
        float bgW = src.Width * drawScale;
        if (bgW < 1f) return;

        float offsetX = -left * zoom * parallax;
        float startX = (float)(-Math.IEEERemainder(offsetX, bgW) - bgW * 0.5f);
        int loops = (int)(viewW / bgW) + 3;
        float bgTopY = clipBottom - src.Height * drawScale;

        for (int i = 0; i < loops; i++)
        {
            float x0 = startX + bgW * i;
            canvas.DrawImage(tex, src, new SKRect(x0, bgTopY, x0 + bgW, clipBottom), Nearest);
        }
    }

    private float ComputeBackgroundScale(BackgroundStyleConfiguration bgConfig, BackgroundStyle style, int clipBottom)
    {
        int maxH = 0;
        void Check(int[]? textures, int idx)
        {
            if (textures == null || idx >= textures.Length || textures[idx] < 0) return;
            var tex = GetBackground(textures[idx]);
            if (tex == null) return;
            int h = (int)GetBgSourceRect(bgConfig, textures[idx], tex).Height;
            if (h > maxH) maxH = h;
        }
        Check(style.Textures, 0);
        Check(style.Textures, 1);
        Check(style.Textures, 2);
        Check(style.SecondaryTextures, 0);
        Check(style.SecondaryTextures, 1);
        return maxH <= 0 ? 1f : Math.Max(1f, (float)clipBottom / maxH);
    }

    private static SKRect GetBgSourceRect(BackgroundStyleConfiguration cfg, int texId, SKImage tex)
    {
        if (cfg.SpriteSheetById != null && cfg.SpriteSheetById.TryGetValue(texId, out var sheet))
        {
            return new SKRect(0, 0, tex.Width / Math.Max(1, sheet.Columns), tex.Height / Math.Max(1, sheet.Rows));
        }
        return new SKRect(0, 0, tex.Width, tex.Height);
    }

    private static SurfaceBiome DetectSurfaceBiome(World world, int minTx, int maxTx, int minTy)
    {
        int left = Math.Clamp(minTx, 0, world.TilesWide - 1);
        int right = Math.Clamp(maxTx, 0, world.TilesWide - 1);
        int width = Math.Max(1, right - left);
        int step = Math.Max(1, width / 5);
        int startY = Math.Max(0, minTy);
        int endY = Math.Min(world.TilesHigh - 1, (int)world.GroundLevel + 10);

        Span<int> counts = stackalloc int[9];
        for (int x = left; x <= right; x += step)
        {
            var biome = SurfaceBiome.Forest;
            if (x < 380 || x > world.TilesWide - 380)
            {
                biome = SurfaceBiome.Ocean;
            }
            else
            {
                for (int y = startY; y <= endY; y++)
                {
                    ref readonly var t = ref world.Tiles[x, y];
                    if (!t.IsActive) continue;
                    biome = t.Type switch
                    {
                        147 or 161 => SurfaceBiome.Snow,
                        60 or 226 => SurfaceBiome.Jungle,
                        53 => SurfaceBiome.Desert,
                        23 or 25 or 112 or 163 => SurfaceBiome.Corruption,
                        199 or 203 or 200 or 208 or 234 => SurfaceBiome.Crimson,
                        109 or 117 or 116 or 164 => SurfaceBiome.Hallow,
                        70 or 190 => SurfaceBiome.Mushroom,
                        _ => biome
                    };
                    if (biome != SurfaceBiome.Forest) break;
                }
            }
            counts[(int)biome]++;
        }

        int best = 0;
        for (int i = 1; i < counts.Length; i++)
            if (counts[i] > counts[best]) best = i;
        return (SurfaceBiome)best;
    }

    private static BackgroundStyle? GetBiomeBackgroundStyle(BackgroundStyleConfiguration cfg, World world, SurfaceBiome biome, int x)
    {
        BackgroundStyle? style = null;
        switch (biome)
        {
            case SurfaceBiome.Ocean: cfg.OceanBackgroundById.TryGetValue(world.BgOcean, out style); break;
            case SurfaceBiome.Desert: cfg.DesertBackgroundById.TryGetValue(world.BgDesert, out style); break;
            case SurfaceBiome.Snow: cfg.SnowBackgroundById.TryGetValue(world.BgSnow, out style); break;
            case SurfaceBiome.Jungle: cfg.JungleBackgroundById.TryGetValue(world.BgJungle, out style); break;
            case SurfaceBiome.Mushroom: cfg.MushroomBackgroundById.TryGetValue(world.MushroomBg, out style); break;
            case SurfaceBiome.Corruption: cfg.CorruptionBackgroundById.TryGetValue(world.BgCorruption, out style); break;
            case SurfaceBiome.Crimson: cfg.CrimsonBackgroundById.TryGetValue(world.BgCrimson, out style); break;
            case SurfaceBiome.Hallow: cfg.HallowBackgroundById.TryGetValue(world.BgHallow, out style); break;
            default:
                byte bg = x <= world.TreeX0 ? world.BgTree :
                          x <= world.TreeX1 ? world.BgTree2 :
                          x <= world.TreeX2 ? world.BgTree3 : world.BgTree4;
                cfg.ForestBackgroundById.TryGetValue(bg, out style);
                break;
        }
        return style;
    }

    private void DrawGlowMasksPass(
        SKCanvas canvas, World world, LayerSettings layers,
        int x0, int y0, int x1, int y1, float left, float top, float zoom, ViewportMask hideMask = default)
    {
        float intensity = layers.LightGlowIntensity;
        bool checkHide = hideMask.Filter is { Hide: true };

        for (int y = y0; y <= y1; y++)
        {
            for (int x = x0; x <= x1; x++)
            {
                if (checkHide && hideMask.IsMasked(world, x, y)) continue;
                ref readonly var tile = ref world.Tiles[x, y];
                if (!tile.IsActive || tile.InActive) continue;
                if (tile.InvisibleBlock && !layers.ShowCoatings) continue;
                if (tile.TileColor is 29 or 30) continue;
                if (tile.Type >= WorldConfiguration.TileProperties.Count) continue;

                var prop = WorldConfiguration.GetTileProperties(tile.Type);

                if (GlowMaskData.TileToGlowIndex.TryGetValue(tile.Type, out int glowIndex))
                {
                    var glowImg = GetGlowMask(glowIndex);
                    if (glowImg == null) continue;

                    var gc = GlowMaskData.GetGlowColor(tile.Type);
                    var keyColor = new SKColor(gc.R, gc.G, gc.B, 255);
                    _glowPaint.ColorFilter = GetOrCreateTintFilter(keyColor);

                    float dx = (x - left) * zoom;
                    float dy = (y - top) * zoom;

                    if (prop.IsFramed)
                    {
                        var ruv = TileProperty.GetRenderUV(tile.Type, tile.U, tile.V);
                        int gw = prop.TextureGrid.X > 0 ? prop.TextureGrid.X : 16;
                        int gh = prop.TextureGrid.Y > 0 ? prop.TextureGrid.Y : 16;
                        int su = Math.Clamp((int)ruv.X, 0, Math.Max(0, glowImg.Width - gw));
                        int sv = Math.Clamp((int)ruv.Y, 0, Math.Max(0, glowImg.Height - gh));
                        int sw = Math.Min(gw, glowImg.Width - su);
                        int sh = Math.Min(gh, glowImg.Height - sv);
                        float ox = sw > 16 ? ((16 - sw) * 0.5f) * (zoom / 16f) : 0f;
                        float oy = sh > 16 ? (16 - sh) * (zoom / 16f) : 0f;
                        canvas.DrawImage(glowImg,
                            new SKRect(su, sv, su + sw, sv + sh),
                            new SKRect(dx + ox, dy + oy, dx + ox + zoom * sw / 16f, dy + oy + zoom * sh / 16f),
                            Nearest, _glowPaint);
                    }
                    else
                    {
                        ushort tileUv = _uvCache.GetTileUv(x, y);
                        if (tileUv != SkiaTileUvCache.Uncached && (tileUv & 0x8000) != 0)
                        {
                            int col = tileUv & 0x00FF;
                            int row = (tileUv >> 8) & 0x7F;
                            int gw = prop.TextureGrid.X > 0 ? prop.TextureGrid.X : 16;
                            int gh = prop.TextureGrid.Y > 0 ? prop.TextureGrid.Y : 16;
                            int u = col * (gw + 2);
                            int v = row * (gh + 2);
                            if (u + gw <= glowImg.Width && v + gh <= glowImg.Height)
                            {
                                canvas.DrawImage(glowImg,
                                    new SKRect(u, v, u + gw, v + gh),
                                    new SKRect(dx, dy, dx + zoom, dy + zoom),
                                    Nearest, _glowPaint);
                            }
                        }
                    }
                }
                else if (prop.IsLight && intensity > 0f && prop.IsFramed && prop.IsOrigin(new Vector2Short(tile.U, tile.V)))
                {
                    var tc = prop.Color;
                    if (tc.R == 0 && tc.G == 0 && tc.B == 0) continue;

                    var frameSize = prop.GetFrameSize(tile.V);
                    int haloRadius = Math.Clamp((int)Math.Max(frameSize.X, frameSize.Y), 1, 4);
                    float radiusPx = haloRadius * zoom;
                    float cx = (x + frameSize.X * 0.5f - left) * zoom;
                    float cy = (y + frameSize.Y * 0.5f - top) * zoom;
                    byte a = (byte)Math.Clamp(96f * intensity, 8f, 140f);
                    var centerColor = new SKColor(tc.R, tc.G, tc.B, a);

                    using var shader = SKShader.CreateRadialGradient(
                        new SKPoint(cx, cy),
                        radiusPx,
                        [centerColor, SKColor.Empty],
                        SKShaderTileMode.Clamp);
                    _haloPaint.Shader = shader;
                    canvas.DrawCircle(cx, cy, radiusPx, _haloPaint);
                    _haloPaint.Shader = null;
                }
            }
        }
    }
}
