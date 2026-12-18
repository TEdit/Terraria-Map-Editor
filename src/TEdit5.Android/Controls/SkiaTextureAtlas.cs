using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using SkiaSharp;
using TEdit.Common;
using TEdit.Geometry;
using TEdit.Render;
using TEdit.Terraria;
using TEdit.Terraria.Objects;
using TEdit.Terraria.Render;
using TEdit.TexturePacks;
using TEdit5.Controls.WorldRenderEngine;
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Inspect;

namespace TEdit5.Android.Controls;

/// <summary>
/// Lazy SkiaSharp texture atlas backed by TEdit5's AppTextures (Vanilla.tpack / user content / mods).
/// Renders surface/underground/underworld backgrounds, DrawAtlas-batched walls and solid tiles,
/// slopes/half-bricks, framed objects, biome trees (tops/branches/palms/mushrooms/cactus),
/// additive glow masks/light halos, liquids, and wires/actuators.
/// </summary>
internal sealed partial class SkiaTextureAtlas : IDisposable
{
    private const int MaxCachedTextures = 320;
    private const long MaxCachedTextureBytes = 96L * 1024 * 1024;
    private const int MaxTintFilters = 128;
    private readonly Dictionary<int, (SKImage? Image, long Stamp)> _tiles = new();
    private readonly Dictionary<int, (SKImage? Image, long Stamp)> _walls = new();
    private readonly Dictionary<string, (SKImage? Image, long Stamp)> _sheets = new(StringComparer.Ordinal);
    private long _accessStamp;
    private long _cachedTextureBytes;
    private readonly SkiaTileUvCache _uvCache = new();
    private readonly Dictionary<uint, SKColorFilter> _tintFilters = new();
    private readonly Dictionary<int, AtlasBatch> _batches = new();
    private readonly List<(int X, int Y)> _specialTiles = new();

    private SKPaint _solidPaint = null!;
    private SKPaint _tintPaint = null!;
    private SKPaint _glowPaint = null!;
    private SKPaint _haloPaint = null!;
    private bool _disposed = true;

    private int _textureGeneration = -1;
    private static readonly SKSamplingOptions Nearest = new(SKFilterMode.Nearest);

    public SkiaTextureAtlas()
    {
        EnsurePaints();
    }

    private void EnsurePaints()
    {
        if (!_disposed) return;
        _solidPaint = new SKPaint { Style = SKPaintStyle.Fill, IsAntialias = false };
        _tintPaint = new SKPaint { IsAntialias = false };
        _glowPaint = new SKPaint { IsAntialias = false, BlendMode = SKBlendMode.Plus };
        _haloPaint = new SKPaint { Style = SKPaintStyle.Fill, IsAntialias = true, BlendMode = SKBlendMode.Plus };
        _disposed = false;
    }

    private static readonly HashSet<int> _gemTreeTileIds = [583, 584, 585, 586, 587, 588, 589];
    private static readonly HashSet<int> _vanityTreeTileIds = [596, 616];
    private const int AshTreeTileId = 634;

    private static readonly HashSet<int> _vineTileIds = [52, 62, 115, 205, 382, 528, 636, 638];
    private static readonly HashSet<int> _spriteFlipTileIds =
    [
        3, 20, 24, 52, 61, 62, 71, 73, 74, 81, 82, 83, 84, 110, 113, 115, 127,
        201, 205, 227, 270, 271, 382, 528, 572, 581, 590, 595, 636, 637, 638, 703
    ];

    private sealed class AtlasBatch
    {
        public SKImage Image = null!;
        public readonly List<SKRect> Sprites = new(128);
        public readonly List<SKRotationScaleMatrix> Matrices = new(128);
        public readonly List<SKColor> Colors = new(128);
        public bool HasTint;

        public void Reset(SKImage image)
        {
            Image = image;
            Sprites.Clear();
            Matrices.Clear();
            Colors.Clear();
            HasTint = false;
        }

        public void Add(SKRect src, float scale, float tx, float ty, SKColor color)
        {
            Sprites.Add(src);
            Matrices.Add(new SKRotationScaleMatrix(scale, 0f, tx, ty));
            Colors.Add(color);
            if (color != SKColors.White) HasTint = true;
        }

        public void Flush(SKCanvas canvas)
        {
            if (Sprites.Count == 0) return;
            var sprites = CollectionsMarshal.AsSpan(Sprites).ToArray();
            var mats = CollectionsMarshal.AsSpan(Matrices).ToArray();
            if (HasTint)
            {
                var cols = CollectionsMarshal.AsSpan(Colors).ToArray();
                canvas.DrawAtlas(Image, sprites, mats, cols, SKBlendMode.Modulate, Nearest, null);
            }
            else
            {
                canvas.DrawAtlas(Image, sprites, mats, Nearest, null);
            }
            Sprites.Clear();
            Matrices.Clear();
            Colors.Clear();
            HasTint = false;
        }
    }

    public void EnsureCurrent()
    {
        EnsurePaints();
        int gen = AppTextures.Generation;
        if (gen == _textureGeneration) return;
        ClearTextures();
        _textureGeneration = gen;
    }

    public void InvalidateUvRange(int x, int y, int width, int height) =>
        _uvCache.InvalidateRange(x, y, width, height);

    public void ResetWorldCache() => _uvCache.Clear();

    private static long EstimateImageBytes(SKImage? img) =>
        img == null ? 0L : (long)img.Width * img.Height * 4L;

    public SKImage? GetTile(int tileId)
    {
        long stamp = ++_accessStamp;
        if (_tiles.TryGetValue(tileId, out var cached))
        {
            _tiles[tileId] = (cached.Image, stamp);
            return cached.Image;
        }
        var img = LoadSheet($"Tiles_{tileId}");
        _tiles[tileId] = (img, stamp);
        _cachedTextureBytes += EstimateImageBytes(img);
        return img;
    }

    public SKImage? GetWall(int wallId)
    {
        long stamp = ++_accessStamp;
        if (_walls.TryGetValue(wallId, out var cached))
        {
            _walls[wallId] = (cached.Image, stamp);
            return cached.Image;
        }
        var img = LoadSheet($"Wall_{wallId}");
        _walls[wallId] = (img, stamp);
        _cachedTextureBytes += EstimateImageBytes(img);
        return img;
    }

    public SKImage? GetMisc(string key)
    {
        long stamp = ++_accessStamp;
        if (_sheets.TryGetValue(key, out var cached))
        {
            _sheets[key] = (cached.Image, stamp);
            return cached.Image;
        }
        var img = LoadSheet(key);
        _sheets[key] = (img, stamp);
        _cachedTextureBytes += EstimateImageBytes(img);
        return img;
    }

    private void EvictTexturesIfNeeded(long minKeepStamp)
    {
        int total = _tiles.Count + _walls.Count + _sheets.Count;
        if (total <= MaxCachedTextures && _cachedTextureBytes <= MaxCachedTextureBytes) return;

        int targetCount = MaxCachedTextures * 3 / 4;
        long targetBytes = MaxCachedTextureBytes * 3 / 4;
        var candidates = new List<(byte Kind, int IntKey, string? StrKey, long Stamp)>(total);
        foreach (var kv in _tiles)
            if (kv.Value.Stamp < minKeepStamp) candidates.Add((0, kv.Key, null, kv.Value.Stamp));
        foreach (var kv in _walls)
            if (kv.Value.Stamp < minKeepStamp) candidates.Add((1, kv.Key, null, kv.Value.Stamp));
        foreach (var kv in _sheets)
            if (kv.Value.Stamp < minKeepStamp) candidates.Add((2, 0, kv.Key, kv.Value.Stamp));

        if (candidates.Count == 0) return;
        candidates.Sort((a, b) => a.Stamp.CompareTo(b.Stamp));
        for (int i = 0; i < candidates.Count && (total > targetCount || _cachedTextureBytes > targetBytes); i++)
        {
            var c = candidates[i];
            switch (c.Kind)
            {
                case 0:
                    if (_tiles.Remove(c.IntKey, out var t))
                    {
                        _cachedTextureBytes = Math.Max(0L, _cachedTextureBytes - EstimateImageBytes(t.Image));
                        t.Image?.Dispose();
                        total--;
                    }
                    break;
                case 1:
                    if (_walls.Remove(c.IntKey, out var w))
                    {
                        _cachedTextureBytes = Math.Max(0L, _cachedTextureBytes - EstimateImageBytes(w.Image));
                        w.Image?.Dispose();
                        total--;
                    }
                    break;
                case 2:
                    if (c.StrKey != null && _sheets.Remove(c.StrKey, out var s))
                    {
                        _cachedTextureBytes = Math.Max(0L, _cachedTextureBytes - EstimateImageBytes(s.Image));
                        s.Image?.Dispose();
                        total--;
                    }
                    break;
            }
        }
    }

    private SKImage? GetBackground(int id) => GetMisc($"Background_{id}");
    private SKImage? GetUnderworld(int id) => GetMisc($"Backgrounds/Underworld {id}");
    private SKImage? GetTree(int id) => id < 0 ? GetTile(5) : GetMisc($"Tiles_5_{id}");
    private SKImage? GetTreeTops(int id) => GetMisc($"Tree_Tops_{id}");
    private SKImage? GetTreeBranches(int id) => GetMisc($"Tree_Branches_{id}");
    private SKImage? GetGlowMask(int id) => GetMisc($"Glow_{id}");

    private static SKImage? LoadSheet(string key)
    {
        using var sheet = AppTextures.Open(key);
        if (sheet == null || sheet.Width <= 0 || sheet.Height <= 0)
            return null;

        int srcRowBytes = sheet.Width * 4;
        if (sheet.ByteCount < srcRowBytes * sheet.Height)
            return null;

        var info = new SKImageInfo(sheet.Width, sheet.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var bitmap = new SKBitmap(info);
        var dstSpan = bitmap.GetPixelSpan();
        int dstRowBytes = bitmap.RowBytes;
        if (dstRowBytes == srcRowBytes)
        {
            sheet.Pixels.AsSpan(0, srcRowBytes * sheet.Height).CopyTo(dstSpan);
        }
        else
        {
            var srcSpan = sheet.Pixels.AsSpan();
            for (int row = 0; row < sheet.Height; row++)
                srcSpan.Slice(row * srcRowBytes, srcRowBytes).CopyTo(dstSpan.Slice(row * dstRowBytes, srcRowBytes));
        }
        bitmap.SetImmutable();
        return SKImage.FromBitmap(bitmap);
    }

    private AtlasBatch GetBatch(int key, SKImage image)
    {
        if (!_batches.TryGetValue(key, out var batch))
        {
            batch = new AtlasBatch();
            _batches[key] = batch;
        }
        if (batch.Sprites.Count == 0 || !ReferenceEquals(batch.Image, image))
        {
            if (batch.Sprites.Count > 0) batch.Reset(image);
            else batch.Image = image;
        }
        return batch;
    }

    private void FlushBatches(SKCanvas canvas)
    {
        foreach (var batch in _batches.Values)
            batch.Flush(canvas);
    }

    public void DrawTexturedView(
        SKCanvas canvas,
        World world,
        LayerSettings layers,
        Vector2Int32? selectedChestPos,
        float left,
        float top,
        float zoom,
        float viewW,
        float viewH,
        int minTx,
        int minTy,
        int maxTx,
        int maxTy,
        ViewportMask mask = default)
    {
        EnsureCurrent();
        long frameTexStamp = _accessStamp;
        long frameUvStamp = _uvCache.CurrentStamp;

        bool hideMasked = mask.Filter is { Hide: true };

        // 1. Depth bands + surface/underworld/underground textured backgrounds
        DrawDepthBackgrounds(canvas, world, layers, left, top, zoom, minTx, minTy, maxTx, maxTy);
        if (layers.ShowBackgrounds && !(hideMasked && mask.Filter?.Background != FilterBackground.Normal))
        {
            DrawSurfaceBackground(canvas, world, layers, left, top, zoom, viewW, viewH, minTx, minTy, maxTx, maxTy);
            DrawUnderworldBackground(canvas, world, layers, left, top, zoom, viewW, viewH, minTy, maxTy);
            DrawUndergroundTileBackgrounds(canvas, world, left, top, zoom, minTx, minTy, maxTx, maxTy);
        }

        int width = world.TilesWide;
        int height = world.TilesHigh;
        int x0 = Math.Max(0, minTx - 2);
        int y0 = Math.Max(0, minTy - 2);
        int x1 = Math.Min(width - 1, maxTx + 2);
        int y1 = Math.Min(height - 1, maxTy + 2);
        float tileScale = zoom / 16f;

        if (hideMasked && mask.Filter is { Background: not FilterBackground.Normal } hideFilter)
        {
            uint argb = hideFilter.BackgroundArgb;
            _solidPaint.Color = hideFilter.Background == FilterBackground.Custom
                ? new SKColor((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb, 255)
                : new SKColor(32, 32, 32, 255);
            for (int y = y0; y <= y1; y++)
            {
                float dy = (y - top) * zoom;
                float dh = (y + 1 - top) * zoom - dy;
                for (int x = x0; x <= x1; x++)
                {
                    if (!mask.IsMasked(world, x, y)) continue;
                    float dx = (x - left) * zoom;
                    canvas.DrawRect(dx, dy, (x + 1 - left) * zoom - dx, dh, _solidPaint);
                }
            }
        }

        // 2. Wall pass (batched via DrawAtlas per wall ID)
        if (layers.ShowWalls)
        {
            for (int y = y0; y <= y1; y++)
            {
                float wy = (y - 0.5f - top) * zoom;
                for (int x = x0; x <= x1; x++)
                {
                    if (hideMasked && mask.IsMasked(world, x, y)) continue;
                    ref readonly var tile = ref world.Tiles[x, y];
                    if (tile.Wall == 0) continue;

                    var wallImg = GetWall(tile.Wall);
                    if (wallImg != null)
                    {
                        ushort wallUv = _uvCache.GetWallUv(x, y);
                        if (wallUv == SkiaTileUvCache.Uncached || (wallUv & 0x8000) == 0)
                        {
                            var uv = WallFraming.CalculateWallFrame(world, x, y, tile.Wall);
                            wallUv = (ushort)(0x8000 | ((uv.Y & 0x7F) << 8) | (uv.X & 0xFF));
                            _uvCache.SetWallUv(x, y, wallUv);
                        }

                        int sx = (wallUv & 0x00FF) * 36;
                        int sy = ((wallUv >> 8) & 0x7F) * 36;
                        if (sx + 32 <= wallImg.Width && sy + 32 <= wallImg.Height)
                        {
                            var tint = ComputeTintColor(tile.WallColor, tile.InvisibleWall, tile.FullBrightWall, false, layers.ShowCoatings);
                            GetBatch(tile.Wall, wallImg).Add(
                                new SKRect(sx, sy, sx + 32, sy + 32),
                                tileScale,
                                (x - 0.5f - left) * zoom,
                                wy,
                                tint);
                        }
                    }
                    else if (tile.Wall < WorldConfiguration.WallProperties.Count)
                    {
                        var wc = WorldConfiguration.WallProperties[tile.Wall].Color;
                        _solidPaint.Color = new SKColor(wc.R, wc.G, wc.B, 255);
                        canvas.DrawRect((x - left) * zoom, (y - top) * zoom, zoom, zoom, _solidPaint);
                    }
                }
            }
            FlushBatches(canvas);
        }

        // 3. Tile pass: batch flat 16x16 solid tiles with DrawAtlas, defer framed/trees/slopes/cactus to ordered overlay pass
        if (layers.ShowTiles)
        {
            _specialTiles.Clear();
            var blendRules = BlendRules.Instance;

            // Expand vertical/horizontal scan slightly so large tree tops above/below/beside viewport don't pop out
            int fx0 = Math.Max(0, minTx - 4);
            int fy0 = Math.Max(0, minTy - 2);
            int fx1 = Math.Min(width - 1, maxTx + 4);
            int fy1 = Math.Min(height - 1, maxTy + 6);

            for (int y = fy0; y <= fy1; y++)
            {
                bool inTileViewY = y >= y0 && y <= y1;
                float dy = (y - top) * zoom;

                for (int x = fx0; x <= fx1; x++)
                {
                    if (hideMasked && mask.IsMasked(world, x, y)) continue;
                    ref readonly var tile = ref world.Tiles[x, y];
                    if (!tile.IsActive) continue;
                    if (tile.Type >= WorldConfiguration.TileProperties.Count) continue;

                    bool inTileView = inTileViewY && x >= x0 && x <= x1;
                    var tileProp = WorldConfiguration.GetTileProperties(tile.Type);

                    bool isSpecial = tileProp.IsFramed || tileProp.IsPlatform || tileProp.IsCactus ||
                                     tile.Type == 323 || tile.BrickStyle != BrickStyle.Full ||
                                     IsTreeWithFoliage(tile.Type) || tile.Type == (int)TileType.MushroomTree;

                    if (isSpecial)
                    {
                        if (inTileView || IsLargeFoliageCandidate(tile))
                            _specialTiles.Add((x, y));
                        continue;
                    }

                    if (!inTileView) continue;

                    var tileImg = GetTile(tile.Type);
                    float dx = (x - left) * zoom;

                    if (tileImg == null)
                    {
                        var tc = tileProp.Color;
                        _solidPaint.Color = new SKColor(tc.R, tc.G, tc.B, 255);
                        canvas.DrawRect(dx, dy, (x + 1 - left) * zoom - dx, (y + 1 - top) * zoom - dy, _solidPaint);
                        continue;
                    }

                    int gridW = tileProp.TextureGrid.X > 0 ? tileProp.TextureGrid.X : 16;
                    int gridH = tileProp.TextureGrid.Y > 0 ? tileProp.TextureGrid.Y : 16;

                    ushort tileUv = _uvCache.GetTileUv(x, y);
                    if (tileUv == SkiaTileUvCache.Uncached || (tileUv & 0x8000) == 0)
                    {
                        var uv = TileFraming.IsGemSpark(tile.Type)
                            ? TileFraming.CalculateSelfFrame8Way(world, x, y)
                            : ComputeBlendUv(world, x, y, width, height, tile.Type, tileProp, blendRules);
                        tileUv = (ushort)(0x8000 | ((uv.Y & 0x7F) << 8) | (uv.X & 0xFF));
                        _uvCache.SetTileUv(x, y, tileUv);
                    }

                    int col = tileUv & 0x00FF;
                    int row = (tileUv >> 8) & 0x7F;
                    int u = col * (gridW + 2);
                    int v = row * (gridH + 2);
                    if (u + gridW > tileImg.Width || v + gridH > tileImg.Height)
                    {
                        u = Math.Min(18, Math.Max(0, tileImg.Width - gridW));
                        v = Math.Min(18, Math.Max(0, tileImg.Height - gridH));
                    }

                    var src = new SKRect(u, v, u + gridW, v + gridH);
                    if (gridW == 16 && gridH == 16)
                    {
                        var tint = ComputeTintColor(tile.TileColor, tile.InvisibleBlock, tile.FullBrightBlock, tile.InActive, layers.ShowCoatings);
                        GetBatch(tile.Type, tileImg).Add(src, tileScale, dx, dy, tint);
                    }
                    else
                    {
                        var dst = new SKRect(dx, dy, (x + 1 - left) * zoom, (y + 1 - top) * zoom);
                        var paint = ConfigurePaint(_tintPaint, tile.TileColor, tile.InvisibleBlock, tile.FullBrightBlock, tile.InActive, layers.ShowCoatings);
                        canvas.DrawImage(tileImg, src, dst, Nearest, paint);
                    }
                }
            }

            FlushBatches(canvas);

            // Draw framed sprites, trees, tops, branches, palms, mushrooms, cactus & slopes in painter order
            foreach (var (sx, sy) in _specialTiles)
            {
                DrawSpecialTile(canvas, world, layers, selectedChestPos, sx, sy, left, top, zoom);
            }

            // 4. GlowMasks & IsLight halos
            if (layers.ShowGlowMasks)
            {
                DrawGlowMasksPass(canvas, world, layers, x0, y0, x1, y1, left, top, zoom, hideMasked ? mask : default);
            }
        }

        // 5. Liquid pass
        if (layers.ShowLiquid)
        {
            var gc = WorldConfiguration.GlobalColors;
            var water = ToSk(gc, "Water", 9, 61, 191, 150);
            var lava = ToSk(gc, "Lava", 253, 32, 3, 185);
            var honey = ToSk(gc, "Honey", 254, 194, 20, 185);
            var shimmer = ToSk(gc, "Shimmer", 186, 118, 255, 185);

            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    if (hideMasked && mask.IsMasked(world, x, y)) continue;
                    ref readonly var tile = ref world.Tiles[x, y];
                    if (tile.LiquidAmount == 0) continue;

                    float frac = tile.LiquidAmount / 255f;
                    float dx = (x - left) * zoom;
                    float dy = (y - top) * zoom;
                    float lh = Math.Max(1f, zoom * frac);

                    _solidPaint.Color = tile.LiquidType switch
                    {
                        LiquidType.Lava => lava,
                        LiquidType.Honey => honey,
                        LiquidType.Shimmer => shimmer,
                        _ => water
                    };
                    canvas.DrawRect(dx, dy + zoom - lh, zoom, lh, _solidPaint);
                }
            }
        }

        // 6. Wire & Actuator overlay pass
        bool anyWire = layers.ShowRedWires || layers.ShowBlueWires || layers.ShowGreenWires || layers.ShowYellowWires;
        if (anyWire || layers.ShowActuators)
        {
            byte wireAlpha = layers.ShowWireTransparency ? (byte)155 : (byte)230;
            float dot = Math.Max(2f, zoom * 0.28f);
            float pad = zoom * 0.12f;

            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    if (hideMasked && mask.IsMasked(world, x, y)) continue;
                    ref readonly var tile = ref world.Tiles[x, y];
                    if (!tile.HasWire && !tile.Actuator) continue;

                    float dx = (x - left) * zoom;
                    float dy = (y - top) * zoom;

                    if (tile.WireRed && layers.ShowRedWires)
                    {
                        _solidPaint.Color = new SKColor(255, 48, 48, wireAlpha);
                        canvas.DrawRect(dx + pad, dy + pad, dot, dot, _solidPaint);
                    }
                    if (tile.WireBlue && layers.ShowBlueWires)
                    {
                        _solidPaint.Color = new SKColor(64, 148, 255, wireAlpha);
                        canvas.DrawRect(dx + zoom - pad - dot, dy + pad, dot, dot, _solidPaint);
                    }
                    if (tile.WireGreen && layers.ShowGreenWires)
                    {
                        _solidPaint.Color = new SKColor(48, 232, 96, wireAlpha);
                        canvas.DrawRect(dx + pad, dy + zoom - pad - dot, dot, dot, _solidPaint);
                    }
                    if (tile.WireYellow && layers.ShowYellowWires)
                    {
                        _solidPaint.Color = new SKColor(255, 228, 48, wireAlpha);
                        canvas.DrawRect(dx + zoom - pad - dot, dy + zoom - pad - dot, dot, dot, _solidPaint);
                    }
                    if (tile.Actuator && layers.ShowActuators)
                    {
                        _solidPaint.Color = new SKColor(190, 210, 255, 160);
                        canvas.DrawRect(dx + zoom * 0.35f, dy + zoom * 0.35f, zoom * 0.3f, zoom * 0.3f, _solidPaint);
                    }
                }
            }
        }

        // 7. Filter / Find darken overlay pass so non-matching tiles dim cleanly
        if (mask.IsDarken)
        {
            byte darkAlpha = (byte)Math.Clamp(mask.Darken * 255f, 40f, 232f);
            _solidPaint.Color = new SKColor(8, 10, 14, darkAlpha);
            for (int y = y0; y <= y1; y++)
            {
                float dy = (y - top) * zoom;
                float dh = (y + 1 - top) * zoom - dy;
                for (int x = x0; x <= x1; x++)
                {
                    if (!mask.IsMasked(world, x, y)) continue;
                    float dx = (x - left) * zoom;
                    canvas.DrawRect(dx, dy, (x + 1 - left) * zoom - dx, dh, _solidPaint);
                }
            }
        }

        EvictTexturesIfNeeded(frameTexStamp);
        _uvCache.EvictIfNeeded(frameUvStamp);
    }

    private static bool IsLargeFoliageCandidate(in Tile tile) =>
        (IsTreeWithFoliage(tile.Type) && tile.U >= 22 && tile.V >= 198) ||
        (tile.Type == (int)TileType.MushroomTree && tile.U >= 36) ||
        (tile.Type == 323 && tile.U >= 88 && tile.U <= 132);

    private static bool IsTreeWithFoliage(int tileType) =>
        tileType == (int)TileType.Tree ||
        _gemTreeTileIds.Contains(tileType) ||
        _vanityTreeTileIds.Contains(tileType) ||
        tileType == AshTreeTileId;

    private static int GetTreeVariantStyle(int tileType)
    {
        if (tileType is >= 583 and <= 589) return tileType - 583 + 22;
        if (tileType == 596) return 29;
        if (tileType == 616) return 30;
        return 31;
    }

    private void DrawSpecialTile(
        SKCanvas canvas, World world, LayerSettings layers, Vector2Int32? selectedChestPos,
        int x, int y, float left, float top, float zoom)
    {
        ref readonly var tile = ref world.Tiles[x, y];
        var tileProp = WorldConfiguration.GetTileProperties(tile.Type);
        float dx = (x - left) * zoom;
        float dy = (y - top) * zoom;

        // Sloped solid / platform / non-tree solid tiles
        if (!tileProp.IsFramed && !tileProp.IsPlatform && !tileProp.IsCactus && tile.Type != 323 && !IsTreeWithFoliage(tile.Type))
        {
            var img = GetTile(tile.Type);
            if (img == null)
            {
                var tc = tileProp.Color;
                _solidPaint.Color = new SKColor(tc.R, tc.G, tc.B, 255);
                canvas.DrawRect(dx, dy, zoom, zoom, _solidPaint);
                return;
            }
            int gw = tileProp.TextureGrid.X > 0 ? tileProp.TextureGrid.X : 16;
            int gh = tileProp.TextureGrid.Y > 0 ? tileProp.TextureGrid.Y : 16;
            ushort tileUv = _uvCache.GetTileUv(x, y);
            if (tileUv == SkiaTileUvCache.Uncached || (tileUv & 0x8000) == 0)
            {
                var uv = TileFraming.IsGemSpark(tile.Type)
                    ? TileFraming.CalculateSelfFrame8Way(world, x, y)
                    : ComputeBlendUv(world, x, y, world.TilesWide, world.TilesHigh, tile.Type, tileProp, BlendRules.Instance);
                tileUv = (ushort)(0x8000 | ((uv.Y & 0x7F) << 8) | (uv.X & 0xFF));
                _uvCache.SetTileUv(x, y, tileUv);
            }
            int col = tileUv & 0x00FF;
            int row = (tileUv >> 8) & 0x7F;
            int u = Math.Clamp(col * (gw + 2), 0, Math.Max(0, img.Width - gw));
            int v = Math.Clamp(row * (gh + 2), 0, Math.Max(0, img.Height - gh));
            var src = new SKRect(u, v, u + gw, v + gh);
            var dst = new SKRect(dx, dy, (x + 1 - left) * zoom, (y + 1 - top) * zoom);
            var paint = ConfigurePaint(_tintPaint, tile.TileColor, tile.InvisibleBlock, tile.FullBrightBlock, tile.InActive, layers.ShowCoatings);
            DrawSlopedTile(canvas, img, src, dst, tile.BrickStyle, paint);
            return;
        }

        var paintRef = ConfigurePaint(_tintPaint, tile.TileColor, tile.InvisibleBlock, tile.FullBrightBlock, tile.InActive, layers.ShowCoatings);

        // Cactus (Tile 80)
        if (tileProp.IsCactus)
        {
            DrawCactusTile(canvas, world, x, y, in tile, dx, dy, zoom, paintRef);
            return;
        }

        // Trees (Normal 5, Gem 583-589, Vanity 596/616, Ash 634, Mushroom 72, Palm 323)
        if (IsTreeWithFoliage(tile.Type) || tile.Type == (int)TileType.MushroomTree || tile.Type == 323)
        {
            if (DrawTreeOrPalmTile(canvas, world, x, y, in tile, tileProp, dx, dy, zoom, paintRef))
                return;
        }

        // Standard framed / platform tiles
        var tileImg = GetTile(tile.Type);
        if (tileImg == null)
        {
            var tc = tileProp.Color;
            _solidPaint.Color = new SKColor(tc.R, tc.G, tc.B, 255);
            canvas.DrawRect(dx, dy, zoom, zoom, _solidPaint);
            return;
        }

        int gridW = tileProp.TextureGrid.X > 0 ? tileProp.TextureGrid.X : 16;
        int gridH = tileProp.TextureGrid.Y > 0 ? tileProp.TextureGrid.Y : 16;
        var renderUv = TileProperty.GetRenderUV(tile.Type, tile.U, tile.V);

        if (tile.IsChest() && selectedChestPos is { } sc &&
            x >= sc.X && x <= sc.X + 1 &&
            y >= sc.Y && y <= sc.Y + 1)
        {
            renderUv.Y += 38;
        }

        int su = Math.Max(0, (int)renderUv.X);
        int sv = Math.Max(0, (int)renderUv.Y);
        int sw = Math.Min(gridW, Math.Max(1, tileImg.Width - su));
        int sh = Math.Min(gridH, Math.Max(1, tileImg.Height - sv));
        if (su >= tileImg.Width || sv >= tileImg.Height)
        {
            su = 0; sv = 0;
            sw = Math.Min(gridW, tileImg.Width);
            sh = Math.Min(gridH, tileImg.Height);
        }

        var fSrc = new SKRect(su, sv, su + sw, sv + sh);
        float scaleW = sw / 16f;
        float scaleH = sh / 16f;
        float offX = sw > 16 ? ((16 - sw) * 0.5f) * (zoom / 16f) : 0f;
        float offY = sh > 16 ? (16 - sh) * (zoom / 16f) : 0f;
        if (_vineTileIds.Contains(tile.Type))
            offY -= 2f * (zoom / 16f);

        var fDst = new SKRect(dx + offX, dy + offY, dx + offX + zoom * scaleW, dy + offY + zoom * scaleH);
        bool flipH = _spriteFlipTileIds.Contains(tile.Type) && (x & 1) == 1;

        if (flipH)
        {
            canvas.Save();
            canvas.Scale(-1f, 1f, (fDst.Left + fDst.Right) * 0.5f, 0f);
            canvas.DrawImage(tileImg, fSrc, fDst, Nearest, paintRef);
            canvas.Restore();
        }
        else
        {
            canvas.DrawImage(tileImg, fSrc, fDst, Nearest, paintRef);
        }
    }

    private bool DrawTreeOrPalmTile(
        SKCanvas canvas, World world, int x, int y, in Tile tile, TileProperty tileProp,
        float dx, float dy, float zoom, SKPaint? paint)
    {
        bool isTreeSpecial = false, isMushroom = false, isBase = false, isLeft = false, isRight = false;
        SKImage? tex = null;
        int treeStyle = 0;
        int palmType = 0;

        if (tile.Type == (int)TileType.Tree)
        {
            int baseX = 0;
            if (tile.U == 66 && tile.V <= 45) ++baseX;
            if (tile.U == 88 && tile.V >= 66 && tile.V <= 110) --baseX;
            if (tile.U == 22 && tile.V >= 132 && tile.V < 198) --baseX;
            if (tile.U == 44 && tile.V >= 132 && tile.V < 198) ++baseX;

            if (tile.U >= 22 && tile.V >= 198)
            {
                isTreeSpecial = true;
                switch (tile.U)
                {
                    case 22: isBase = true; break;
                    case 44: isLeft = true; ++baseX; break;
                    case 66: isRight = true; --baseX; break;
                }
            }

            int checkX = Math.Clamp(x + baseX, 0, world.TilesWide - 1);
            if (isTreeSpecial)
            {
                treeStyle = world.GetTreeStyleAtPosition(checkX, y);
                tex = isBase ? GetTreeTops(treeStyle) : GetTreeBranches(treeStyle);
            }
            else
            {
                int treeType = -1;
                for (int i = 0; i < 100 && y + i < world.TilesHigh; i++)
                {
                    ref readonly var ct = ref world.Tiles[checkX, y + i];
                    if (!ct.IsActive) continue;
                    bool found = true;
                    switch (ct.Type)
                    {
                        case 2: treeType = -1; break;
                        case 23: treeType = 0; break;
                        case 60: treeType = y <= world.GroundLevel ? 1 : 5; break;
                        case 70: treeType = 6; break;
                        case 109: treeType = 2; break;
                        case 147: treeType = 3; break;
                        case 199: treeType = 4; break;
                        default: found = false; break;
                    }
                    if (found) break;
                }
                tex = GetTree(treeType);
            }
        }
        else if (IsTreeWithFoliage(tile.Type))
        {
            if (tile.U >= 22 && tile.V >= 198)
            {
                isTreeSpecial = true;
                switch (tile.U)
                {
                    case 22: isBase = true; break;
                    case 44: isLeft = true; break;
                    case 66: isRight = true; break;
                }
                treeStyle = GetTreeVariantStyle(tile.Type);
                tex = isBase ? GetTreeTops(treeStyle) : GetTreeBranches(treeStyle);
            }
            else
            {
                tex = GetTile(tile.Type);
            }
        }
        else if (tile.Type == (int)TileType.MushroomTree && tile.U >= 36)
        {
            isMushroom = true;
            tex = GetMisc("Shroom_Tops");
        }
        else if (tile.Type == 323)
        {
            for (int i = 0; i < 100 && y + i < world.TilesHigh; i++)
            {
                ref readonly var ct = ref world.Tiles[x, y + i];
                if (!ct.IsActive) continue;
                bool found = true;
                switch (ct.Type)
                {
                    case 53: palmType = 0; break;
                    case 112: palmType = 3; break;
                    case 116: palmType = 2; break;
                    case 234: palmType = 1; break;
                    default: found = false; break;
                }
                if (found) break;
            }
            if (tile.U >= 88 && tile.U <= 132)
            {
                isTreeSpecial = true;
                isBase = true;
                tex = GetTreeTops(15);
            }
            else
            {
                tex = GetTile(323);
            }
        }

        if (tex == null) return false;

        if (isTreeSpecial)
        {
            int sx = 0, sy = 0, sw = 40, sh = 40;
            float ox = 0f, oy = 0f;
            int treeFrame = Math.Abs(x) % 3;

            if (isBase)
            {
                sw = 80; sh = 80;
                if (tile.Type == 323)
                {
                    sy = palmType * (sh + 2);
                    sx = ((tile.U - 88) / 22) * (sw + 2);
                    ox = tile.V * zoom / 16f;
                }
                else
                {
                    switch (treeStyle)
                    {
                        case 2: case 11: case 13: sw = 114; sh = 96; break;
                        case 3: sx = treeFrame * (82 * 3); sh = 140; break;
                        case >= 22 and <= 28: case 31: sw = 116; sh = 96; break;
                        case 29: case 30: sw = 118; sh = 96; break;
                    }
                    if (treeStyle != 3) sx += treeFrame * (sw + 2);
                }
                ox += ((16 - sw) * 0.5f) * (zoom / 16f);
                oy += (16 - sh) * (zoom / 16f);
            }
            else if (isLeft)
            {
                sx = 0;
                if (treeStyle == 3) sy = treeFrame * (42 * 3);
                sy += treeFrame * (sh + 2);
                ox = (16 - sw) * (zoom / 16f);
                oy = ((16 - sh) * 0.5f) * (zoom / 16f);
            }
            else if (isRight)
            {
                sx = 42;
                if (treeStyle == 3) sy = treeFrame * (42 * 3);
                sy += treeFrame * (sh + 2);
                oy = ((16 - sh) * 0.5f) * (zoom / 16f);
            }

            if (sx + sw <= tex.Width && sy + sh <= tex.Height)
            {
                var src = new SKRect(sx, sy, sx + sw, sy + sh);
                var dst = new SKRect(dx + ox, dy + oy, dx + ox + zoom * sw / 16f, dy + oy + zoom * sh / 16f);
                canvas.DrawImage(tex, src, dst, Nearest, paint);
            }
            return true;
        }

        if (isMushroom)
        {
            const int sw = 60, sh = 42;
            int sx = Math.Clamp((tile.V / 18) * 62, 0, Math.Max(0, tex.Width - sw));
            float ox = ((16 - sw) * 0.5f) * (zoom / 16f);
            float oy = (16 - sh) * (zoom / 16f);
            var src = new SKRect(sx, 0, sx + Math.Min(sw, tex.Width - sx), Math.Min(sh, tex.Height));
            var dst = new SKRect(dx + ox, dy + oy, dx + ox + zoom * src.Width / 16f, dy + oy + zoom * src.Height / 16f);
            canvas.DrawImage(tex, src, dst, Nearest, paint);
            return true;
        }

        // Standard trunk (Normal/Variant Tree or Palm trunk)
        int gw = tileProp.TextureGrid.X > 0 ? tileProp.TextureGrid.X : 20;
        int gh = tileProp.TextureGrid.Y > 0 ? tileProp.TextureGrid.Y : 20;
        int su = Math.Max(0, (int)tile.U);
        int sv = tile.Type == 323 ? 22 * palmType : Math.Max(0, (int)tile.V);
        float px = tile.Type == 323 ? tile.V * zoom / 16f : ((16 - gw) * 0.5f) * (zoom / 16f);
        float py = tile.Type == 323 ? 0f : (16 - gh) * (zoom / 16f);

        if (su + gw <= tex.Width && sv + gh <= tex.Height)
        {
            var src = new SKRect(su, sv, su + gw, sv + gh);
            var dst = new SKRect(dx + px, dy + py, dx + px + zoom * gw / 16f, dy + py + zoom * gh / 16f);
            canvas.DrawImage(tex, src, dst, Nearest, paint);
        }
        return true;
    }

    private void DrawCactusTile(
        SKCanvas canvas, World world, int x, int y, in Tile tile,
        float dx, float dy, float zoom, SKPaint? paint)
    {
        ushort tileUv = _uvCache.GetTileUv(x, y);
        if (tileUv == SkiaTileUvCache.Uncached || (tileUv & 0x8000) == 0)
        {
            bool hasE = x + 1 < world.TilesWide && world.Tiles[x + 1, y].IsActive && world.Tiles[x + 1, y].Type == tile.Type;
            bool hasN = y - 1 >= 0 && world.Tiles[x, y - 1].IsActive && world.Tiles[x, y - 1].Type == tile.Type;
            bool hasW = x - 1 >= 0 && world.Tiles[x - 1, y].IsActive && world.Tiles[x - 1, y].Type == tile.Type;
            bool hasS = y + 1 < world.TilesHigh && world.Tiles[x, y + 1].IsActive && world.Tiles[x, y + 1].Type == tile.Type;

            int uvX = (hasW && !hasE && hasS && !hasN) ? 3 :
                      (hasE && !hasW && hasS && !hasN) ? 2 : 0;
            int uvY = hasN ? 1 : 0;

            int variantOffset = 0;
            for (int i = 0; i < 100 && y + i < world.TilesHigh; i++)
            {
                ref readonly var ct = ref world.Tiles[x, y + i];
                if (!ct.IsActive) continue;
                if (ct.Type == (int)TileType.CrimsandBlock) { variantOffset = 24; break; }
                if (ct.Type == (int)TileType.EbonsandBlock) { variantOffset = 16; break; }
                if (ct.Type == (int)TileType.PearlsandBlock) { variantOffset = 8; break; }
                if (ct.Type == 53) break;
            }
            uvX += variantOffset;
            tileUv = (ushort)(0x8000 | ((uvY & 0x7F) << 8) | (uvX & 0xFF));
            _uvCache.SetTileUv(x, y, tileUv);
        }

        int col = tileUv & 0x00FF;
        int row = (tileUv >> 8) & 0x7F;
        SKImage? cactusImg = col switch
        {
            >= 24 => GetMisc("Crimson_Cactus"),
            >= 16 => GetMisc("Evil_Cactus"),
            >= 8 => GetMisc("Good_Cactus"),
            _ => GetTile(tile.Type)
        };
        if (cactusImg == null) return;

        int u = (col % 8) * 18;
        int v = row * 18;
        if (u + 16 <= cactusImg.Width && v + 16 <= cactusImg.Height)
        {
            canvas.DrawImage(cactusImg, new SKRect(u, v, u + 16, v + 16), new SKRect(dx, dy, dx + zoom, dy + zoom), Nearest, paint);
        }
    }

    private static Vector2Int32 ComputeBlendUv(
        World world, int x, int y, int width, int height, ushort curType, TileProperty prop, BlendRules rules)
    {
        bool SameOrMerge(int nx, int ny)
        {
            if (nx < 0 || ny < 0 || nx >= width || ny >= height) return true;
            ref readonly var n = ref world.Tiles[nx, ny];
            if (!n.IsActive) return false;
            if (prop.MergeWith is -1) return true;
            if (prop.IsStone) return n.Type < WorldConfiguration.TileProperties.Count && WorldConfiguration.GetTileProperties(n.Type).IsStone;
            if (n.Type == curType) return true;
            return n.Type < WorldConfiguration.TileProperties.Count && prop.Merges(WorldConfiguration.GetTileProperties(n.Type));
        }

        uint sameStyle = 0;
        if (SameOrMerge(x + 1, y)) sameStyle |= 0x0001;
        if (SameOrMerge(x, y - 1)) sameStyle |= 0x0010;
        if (SameOrMerge(x - 1, y)) sameStyle |= 0x0100;
        if (SameOrMerge(x, y + 1)) sameStyle |= 0x1000;
        if (SameOrMerge(x + 1, y - 1)) sameStyle |= 0x00010000;
        if (SameOrMerge(x - 1, y - 1)) sameStyle |= 0x00100000;
        if (SameOrMerge(x - 1, y + 1)) sameStyle |= 0x01000000;
        if (SameOrMerge(x + 1, y + 1)) sameStyle |= 0x10000000;

        uint mergeMask = 0;
        int strictness = 0;
        if (prop.MergeWith is > -1 and int mergeTarget)
        {
            bool IsMergeTarget(int nx, int ny) =>
                nx >= 0 && ny >= 0 && nx < width && ny < height &&
                world.Tiles[nx, ny].IsActive && world.Tiles[nx, ny].Type == mergeTarget;

            if (IsMergeTarget(x + 1, y)) mergeMask |= 0x0001;
            if (IsMergeTarget(x, y - 1)) mergeMask |= 0x0010;
            if (IsMergeTarget(x - 1, y)) mergeMask |= 0x0100;
            if (IsMergeTarget(x, y + 1)) mergeMask |= 0x1000;
            if (IsMergeTarget(x + 1, y - 1)) mergeMask |= 0x00010000;
            if (IsMergeTarget(x - 1, y - 1)) mergeMask |= 0x00100000;
            if (IsMergeTarget(x - 1, y + 1)) mergeMask |= 0x01000000;
            if (IsMergeTarget(x + 1, y + 1)) mergeMask |= 0x10000000;
            strictness = 1;
        }
        if (prop.IsGrass) strictness = 2;

        int variant = TileFraming.DetermineFrameNumber(curType, x, y);
        return rules.GetUVForMasks(sameStyle, mergeMask, strictness, variant);
    }

    private static void DrawSlopedTile(SKCanvas canvas, SKImage img, SKRect src, SKRect dst, BrickStyle style, SKPaint? paint)
    {
        if (style == BrickStyle.HalfBrick)
        {
            var halfSrc = new SKRect(src.Left, src.Top, src.Right, src.Top + src.Height * 0.5f);
            var halfDst = new SKRect(dst.Left, dst.Top + dst.Height * 0.5f, dst.Right, dst.Bottom);
            canvas.DrawImage(img, halfSrc, halfDst, Nearest, paint);
            return;
        }

        using var builder = new SKPathBuilder();
        switch (style)
        {
            case BrickStyle.SlopeTopRight:
                builder.MoveTo(dst.Left, dst.Top);
                builder.LineTo(dst.Right, dst.Bottom);
                builder.LineTo(dst.Left, dst.Bottom);
                break;
            case BrickStyle.SlopeTopLeft:
                builder.MoveTo(dst.Right, dst.Top);
                builder.LineTo(dst.Right, dst.Bottom);
                builder.LineTo(dst.Left, dst.Bottom);
                break;
            case BrickStyle.SlopeBottomRight:
                builder.MoveTo(dst.Left, dst.Top);
                builder.LineTo(dst.Right, dst.Top);
                builder.LineTo(dst.Left, dst.Bottom);
                break;
            case BrickStyle.SlopeBottomLeft:
                builder.MoveTo(dst.Left, dst.Top);
                builder.LineTo(dst.Right, dst.Top);
                builder.LineTo(dst.Right, dst.Bottom);
                break;
            default:
                canvas.DrawImage(img, src, dst, Nearest, paint);
                return;
        }
        builder.Close();
        using var path = builder.Detach();

        canvas.Save();
        canvas.ClipPath(path, antialias: false);
        canvas.DrawImage(img, src, dst, Nearest, paint);
        canvas.Restore();
    }

    private static SKColor ComputeTintColor(byte paintColor, bool invisible, bool fullBright, bool inactive, bool showCoatings)
    {
        byte r = 255, g = 255, b = 255, a = 255;

        if (showCoatings)
        {
            if (invisible) { r = g = b = 165; a = 190; }
            else if (!fullBright) { r = g = b = 225; }
        }

        if (inactive)
        {
            r = (byte)(r * 0.55f);
            g = (byte)(g * 0.55f);
            b = (byte)(b * 0.55f);
        }

        if (paintColor > 0 && paintColor < WorldConfiguration.PaintProperties.Count)
        {
            if (paintColor == 29)
            {
                r = (byte)(r * 0.28f); g = (byte)(g * 0.28f); b = (byte)(b * 0.28f);
            }
            else if (paintColor != 30)
            {
                var p = WorldConfiguration.PaintProperties[paintColor].Color;
                r = (byte)((r * (128 + p.R / 2)) / 255);
                g = (byte)((g * (128 + p.G / 2)) / 255);
                b = (byte)((b * (128 + p.B / 2)) / 255);
            }
        }

        return new SKColor(r, g, b, a);
    }

    private SKColorFilter GetOrCreateTintFilter(SKColor c)
    {
        uint key = (uint)c;
        if (!_tintFilters.TryGetValue(key, out var filter))
        {
            if (_tintFilters.Count >= MaxTintFilters)
            {
                if (!_disposed)
                {
                    _tintPaint.ColorFilter = null;
                    _glowPaint.ColorFilter = null;
                }
                foreach (var old in _tintFilters.Values) old.Dispose();
                _tintFilters.Clear();
            }
            filter = SKColorFilter.CreateBlendMode(c, SKBlendMode.Modulate);
            _tintFilters[key] = filter;
        }
        return filter;
    }

    private SKPaint? ConfigurePaint(
        SKPaint scratch, byte paintColor, bool invisible, bool fullBright, bool inactive, bool showCoatings)
    {
        var c = ComputeTintColor(paintColor, invisible, fullBright, inactive, showCoatings);
        if (c == SKColors.White) return null;
        scratch.ColorFilter = GetOrCreateTintFilter(c);
        return scratch;
    }

    private static SKColor ToSk(IReadOnlyDictionary<string, TEditColor> dict, string key, byte r, byte g, byte b, byte alpha) =>
        dict.TryGetValue(key, out var c) ? new SKColor(c.R, c.G, c.B, alpha) : new SKColor(r, g, b, alpha);

    private void ClearTextures()
    {
        foreach (var entry in _tiles.Values) entry.Image?.Dispose();
        foreach (var entry in _walls.Values) entry.Image?.Dispose();
        foreach (var entry in _sheets.Values) entry.Image?.Dispose();
        _tiles.Clear();
        _walls.Clear();
        _sheets.Clear();
        _batches.Clear();
        _uvCache.Clear();
        _cachedTextureBytes = 0;
    }

    public void Dispose()
    {
        ClearTextures();
        if (!_disposed)
        {
            _tintPaint.ColorFilter = null;
            _glowPaint.ColorFilter = null;
        }
        foreach (var f in _tintFilters.Values) f.Dispose();
        _tintFilters.Clear();
        _textureGeneration = -1;
        if (_disposed) return;
        _disposed = true;
        _solidPaint.Dispose();
        _tintPaint.Dispose();
        _glowPaint.Dispose();
        _haloPaint.Dispose();
    }
}
