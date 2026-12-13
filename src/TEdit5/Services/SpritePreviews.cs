using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using TEdit.Terraria;
using TEdit.Terraria.Objects;

namespace TEdit5.Services;

/// <summary>Use the viewport's texture catalog without touching its graphics context.
/// The caller owns only the requested crop or the open editor's sheet.</summary>
internal static class SpritePreviews
{
    public static string? ContentDirectory => AppTextures.ContentDirectory;
    public static bool IsAvailable => AppTextures.IsAvailable;

    static SpritePreviews() => AppTextures.Changed += Invalidate;

    private static int _generation = AppTextures.Generation;
    private static readonly object CacheLock = new();
    private static void Invalidate()
    {
        lock (CacheLock)
        {
            _generation = AppTextures.Generation;
            _active?.Dispose();
            _active = null;
            Crops.Clear();
            Recent.Clear();
            CachedBytes = 0;
        }
    }

    // Cached RGBA crops are independent of each row's disposable Bitmap.
    private const int CropBudget = 16 * 1024 * 1024;
    private const int SheetBudget = 8 * 1024 * 1024;
    private readonly record struct Asset(string Kind, int Id, int Variant = -1, string? Mod = null, string? Name = null);
    internal readonly record struct Grid(int Columns, int Rows, int GapX, int GapY, short[]? Heights);
    private readonly record struct Key(Asset Asset, PixelRect Crop, Grid Grid = default, bool Clip = false);
    private static readonly Dictionary<Key, LinkedListNode<(Key Key, PixelSize Size, byte[] Bytes)>> Crops = [];
    private static readonly LinkedList<(Key Key, PixelSize Size, byte[] Bytes)> Recent = new();
    private static readonly SemaphoreSlim Decoder = new(1);
    private static Sheet? _active;
    internal static int CachedBytes { get; private set; }
    internal static int SheetsDecoded { get; private set; }

    private sealed record Sheet(Asset Asset, int Width, int Height, byte[] Bytes, IDisposable owner) : IDisposable
    {
        public TEdit.TexturePacks.TextureSheet? Extra { get; init; }
        public int Payload => Bytes.Length + (Extra?.ByteCount ?? 0);
        public void Dispose()
        {
            Extra?.Dispose();
            owner.Dispose();
        }
    }

    public static ValueTask<Bitmap?> ThumbnailAsync(SpriteItem sprite, CancellationToken cancellation,
        TileProperty? tile = null, int biome = -1, World? world = null, short[]? heights = null)
    {
        Dispatcher.UIThread.VerifyAccess();
        cancellation.ThrowIfCancellationRequested();
        if (sprite.Tile >= WorldConfiguration.TileProperties.Count || sprite.Tile >= WorldConfiguration.TileCount)
            return ValueTask.FromResult<Bitmap?>(null);
        tile ??= WorldConfiguration.TileProperties[sprite.Tile];
        if (SpecialSource(sprite, tile, biome, world) is { } source)
        {
            var asset = source.Kind switch
            {
                PreviewTextureType.Tree when source.Id >= 0 => new Asset("Tiles_5", source.Id),
                PreviewTextureType.TreeTops => new Asset("Tree_Tops", source.Id),
                PreviewTextureType.TreeBranch => new Asset("Tree_Branches", source.Id),
                PreviewTextureType.Item => new Asset("Item", source.Id),
                _ => new Asset("Tile", sprite.Tile)
            };
            return GetAsync(new Key(asset, source.Rect, Clip: true), cancellation);
        }
        if (Dropper(sprite.Tile) is int gore)
            return GetAsync(new Key(new Asset("Gore", gore), new PixelRect(0, 80, 16, 16)), cancellation);
        var (crop, grid) = Cells(sprite, tile, biome, heights);
        if (crop.Width <= 0 || crop.Height <= 0) return ValueTask.FromResult<Bitmap?>(null);
        return GetAsync(new Key(new Asset("Tile", sprite.Tile), crop, grid), cancellation);
    }

    internal static int? Dropper(int tile) => tile switch
    {
        373 => 706, 374 => 716, 375 => 717, 461 => 943, 709 => 1383, _ => null
    };

    private static readonly short[] GateHeights = [18, 16, 16, 16, 18];

    internal static (PixelRect Crop, Grid Layout) Cells(SpriteItem sprite, TileProperty tile, int biome, short[]? heights)
    {
        var count = sprite.SizeTiles;
        if (count.X <= 0 || count.Y <= 0) return default;
        var offset = BiomeOffset(tile, biome);
        var uv = TileProperty.GetRenderUV(sprite.Tile, sprite.UV.X, sprite.UV.Y);
        int x = uv.X, y = uv.Y;
        // These stacked animation frames have different world and sheet strides.
        switch (sprite.Tile)
        {
            case 388 or 389:
                heights ??= GateHeights;
                if (y == 100) y = 94;
                break;
            case 406: y = (y / 54) switch { 1 => 56, 2 => 336, _ => y }; break;
            case 658: y = (y / 54) switch { 1 => 540, 2 => 1080, _ => y }; break;
            case 733:
                x = x % 54 + (y < 54 ? 54 : 0);
                y %= 54;
                break;
        }
        if (heights?.Length != count.Y) heights = null;
        int width = count.X * sprite.SizePixelsInterval.X - tile.FrameGap.X;
        int height = count.Y * sprite.SizePixelsInterval.Y - tile.FrameGap.Y;
        if (heights != null)
        {
            height = (count.Y - 1) * tile.FrameGap.Y;
            foreach (short h in heights)
            {
                if (h <= 0) return default;
                height += h;
            }
        }
        if (width <= 0 || height <= 0) return default;
        return (new PixelRect(x + offset.X, y + offset.Y, width, height),
            new Grid(count.X, count.Y, tile.FrameGap.X, tile.FrameGap.Y, heights));
    }

    internal static TEdit.Geometry.Vector2Short BiomeOffset(TileProperty tile, int biome) =>
        tile.BiomeVariants is { } variants && (uint)biome < variants.Count ? variants[biome].UvOffset : default;

    // The browser uses its biome selector. The placement preview can resolve the exact tree at the cursor.
    internal readonly record struct SpriteSource(PreviewTextureType Kind, int Id, PixelRect Rect, int OffsetX, int OffsetY);

    internal static SpriteSource? SpecialSource(SpriteItem sprite, TileProperty tile, int biome, World? world,
        int x = -1, int y = -1)
    {
        var config = sprite.PreviewConfig;
        if (config?.SourceRect is not { Width: > 0, Height: > 0 } rect)
        {
            if (tile.Frames is { } frames && (uint)sprite.Style < frames.Count &&
                frames[sprite.Style].SourceRect is [>= 0, >= 0, > 0, > 0] crop)
                return new(PreviewTextureType.Tile, sprite.Tile, new(crop[0], crop[1], crop[2], crop[3]), 0, 0);
            return null;
        }

        bool automatic = biome < 0 && world != null && x >= 0 && y >= 0;
        int style = config.TextureStyle;
        var source = new PixelRect(rect.X, rect.Y, rect.Width, rect.Height);
        int dx = config.Offset.X, dy = config.Offset.Y;
        switch (config.TextureType)
        {
            case PreviewTextureType.Tree:
                int trunk = automatic ? world!.GetTreeTypeAtPosition(x, y) : biome >= 0 ? biome - 1 : style;
                return new(PreviewTextureType.Tree, trunk, source, dx, dy);
            case PreviewTextureType.TreeTops:
            case PreviewTextureType.TreeBranch:
                if (style <= 0)
                    style = automatic ? world!.GetTreeStyleAtPosition(x, y) : TreeStyle(biome, world);
                if (config.TextureType == PreviewTextureType.TreeTops)
                {
                    (int w, int h) = style switch
                    {
                        2 or 11 or 13 => (114, 96),
                        3 => (80, 140),
                        _ => (rect.Width, rect.Height)
                    };
                    source = new(rect.X / (rect.Width + 2) * (w + 2), rect.Y, w, h);
                    dx = (16 - w) / 2;
                    dy = 16 - h;
                }
                return new(config.TextureType, style, source, dx, dy);
            case PreviewTextureType.PalmTreeTop:
                int palm = automatic ? world!.GetPalmTreeTypeAtPosition(x, y) : Math.Max(0, biome);
                bool oasis = palm >= 4;
                source = oasis ? new(rect.X / 82 * 116, (palm - 4) * 98, 114, 98)
                               : new(rect.X, palm * 82, 80, 80);
                return new(PreviewTextureType.TreeTops, oasis ? 21 : 15, source, (16 - source.Width) / 2, 16 - source.Height);
            case PreviewTextureType.PalmTree:
                int row = automatic ? world!.GetPalmTreeTypeAtPosition(x, y) * 22 : BiomeOffset(tile, biome).Y;
                return new(PreviewTextureType.Tile, 323, new(rect.X, row, rect.Width, rect.Height), dx, dy);
            case PreviewTextureType.Item:
                return new(config.TextureType, style, source, dx, dy);
            default:
                if (sprite.Tile == 751 && x >= 0)
                    source = new(rect.X, rect.Y + (x + y * 2) % 7 * rect.Height, rect.Width, rect.Height);
                return new(PreviewTextureType.Tile, sprite.Tile, source, dx, dy);
        }
    }

    private static int TreeStyle(int biome, World? world) => biome switch
    {
        0 when world is { TreeStyle0: > 0 } => 5 + world.TreeStyle0,
        1 or 3 or 5 => biome,
        2 => world?.BgJungle == 1 ? 11 : 2,
        4 => world?.BgSnow switch { 0 => 12, 2 or 3 or 4 or 32 or 42 => 16, _ => 4 },
        6 => 13,
        7 => 14,
        _ => 0
    };

    public static ValueTask<Bitmap?> PreviewAsync(string kind, int id, int u, int v, CancellationToken cancellation, int variant = -1)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (id < 0 || (id == 0 && kind != "Tile")) return ValueTask.FromResult<Bitmap?>(null);
        PixelRect crop;
        Grid grid = default;
        switch (kind)
        {
            case "Wall":
                crop = new PixelRect(44, 44, 16, 16);
                break;
            case "Item":
            case "Npc":
                crop = default; // Source dimensions are available after decoding.
                break;
            case "Tile" when id < WorldConfiguration.TileCount && id < WorldConfiguration.TileProperties.Count:
                var tile = WorldConfiguration.TileProperties[id];
                if (!tile.IsFramed && u < 0 && v < 0)
                {
                    crop = new PixelRect(18, 18, 16, 16);
                    break;
                }
                var frame = tile.Frames?.FirstOrDefault(f => u < 0 && v < 0 || f.UV.X == u && f.UV.Y == v);
                var size = frame?.Size ?? default;
                if (size.X <= 0 || size.Y <= 0)
                    size = tile.FrameSize is { Length: > 0 } ? tile.FrameSize[0] : new(1, 1);
                var uv = TileProperty.GetRenderUV((ushort)id, u < 0 ? frame?.UV.X ?? 0 : (short)u,
                    v < 0 ? frame?.UV.Y ?? 0 : (short)v);
                if (id is 597 or 617 && size.X == 3 && size.Y == 4)
                    return GetAsync(new Key(new Asset("Tile", id), new PixelRect(uv.X, uv.Y, 52, 70), LayeredGrid), cancellation);
                if (Dropper(id) is int gore)
                    return GetAsync(new Key(new Asset("Gore", gore), new PixelRect(0, 80, 16, 16)), cancellation);
                // Read the full source rectangle, then stitch its cells without the sheet gutters.
                grid = new Grid(size.X, size.Y, tile.FrameGap.X, tile.FrameGap.Y, null);
                crop = new PixelRect(uv.X, uv.Y, Math.Max(1, size.X * (tile.TextureGrid.X + tile.FrameGap.X) - tile.FrameGap.X),
                    Math.Max(1, size.Y * (tile.TextureGrid.Y + tile.FrameGap.Y) - tile.FrameGap.Y));
                break;
            default:
                return ValueTask.FromResult<Bitmap?>(null);
        }
        return GetAsync(new Key(new Asset(kind, id, kind == "Npc" ? variant : -1), crop, grid), cancellation);
    }

    // Mod IDs are world-local. Cache the archive identity so the same ID in a
    // different world cannot return a crop from an unrelated mod.
    public static Task<Bitmap?> LoadModAsync(string modName, string category, string name,
        CancellationToken cancellationToken, PixelRect? crop = null)
    {
        Dispatcher.UIThread.VerifyAccess();
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(modName) || string.IsNullOrWhiteSpace(name) ||
            category is not ("Tiles" or "Walls" or "Items") || crop is { Width: <= 0 } or { Height: <= 0 })
            return Task.FromResult<Bitmap?>(null);
        var asset = new Asset(category, 0, Mod: modName, Name: name);
        return GetAsync(new Key(asset, crop ?? default), cancellationToken).AsTask();
    }

    private static async ValueTask<Bitmap?> GetAsync(Key key, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (key.Asset.Mod == null && !IsAvailable) return null;
        if (_generation != AppTextures.Generation) Invalidate();
        int generation = _generation;
        var cached = TryGet(key);
        var pixels = cached ?? await DecodeCropAsync(key, generation, cancellation);
        cancellation.ThrowIfCancellationRequested();
        if (generation != AppTextures.Generation || pixels == null) return null;
        return ToBitmap(pixels.Value.Bytes, pixels.Value.Size);
    }

    private static async Task<(PixelSize Size, byte[] Bytes)?> DecodeCropAsync(
        Key key, int generation, CancellationToken cancellation)
    {
        // Release the decoder even if the caller's dispatcher shuts down during a read.
        await Decoder.WaitAsync(cancellation).ConfigureAwait(false);
        Sheet? sheet = null;
        try
        {
            cancellation.ThrowIfCancellationRequested();
            lock (CacheLock)
            {
                if (generation != _generation) return null;
                if (TryGet(key) is { } ready) return ready;
                sheet = _active;
                _active = null;
            }
            if (sheet?.Asset != key.Asset)
            {
                sheet?.Dispose();
                sheet = null;
                sheet = await Task.Run(() => Decode(key.Asset), cancellation).ConfigureAwait(false);
                if (sheet == null) return null;
                SheetsDecoded++;
            }
            cancellation.ThrowIfCancellationRequested();
            if (CopyCrop(key, sheet) is not { } copied) return null;
            var (size, bytes) = copied;

            lock (CacheLock)
            {
                if (generation != _generation) return null;
                if (bytes.Length > CropBudget) return (size, bytes);
                while (CachedBytes + bytes.Length > CropBudget || Crops.Count >= 4096)
                {
                    var oldest = Recent.Last!.Value;
                    Recent.RemoveLast();
                    Crops.Remove(oldest.Key);
                    CachedBytes -= oldest.Bytes.Length;
                }
                Crops.Add(key, Recent.AddFirst((key, size, bytes)));
                CachedBytes += bytes.Length;
            }
            return (size, bytes);
        }
        finally
        {
            lock (CacheLock)
            {
                if (generation == _generation && sheet?.Payload <= SheetBudget) _active = sheet;
                else sheet?.Dispose();
            }
            Decoder.Release();
        }
    }

    private static readonly Grid LayeredGrid = new(3, 4, 2, 2, null);

    // The browser normally warms this crop before the GPU preview needs it. If the cursor
    // gets there first, decode just this style without waiting for the UI decoder queue.
    internal static byte[]? LayeredPixels(int id, int u, int v)
    {
        var key = new Key(new Asset("Tile", id), new PixelRect(u, v, 52, 70), LayeredGrid);
        if (TryGet(key) is { } cached) return cached.Bytes;
        using var sheet = Decode(key.Asset);
        return sheet == null ? null : CopyCrop(key, sheet)?.Bytes;
    }

    private static (PixelSize Size, byte[] Bytes)? CopyCrop(Key key, Sheet sheet)
    {
        var crop = key.Crop;
        bool layered = key.Asset is { Kind: "Tile", Id: 597 or 617 } && key.Grid == LayeredGrid;
        if (layered && key.Asset.Id == 617) crop = new PixelRect(crop.X % 54, crop.Y, crop.Width, crop.Height);
        if (crop == default && (key.Asset.Kind == "Item" || key.Asset.Mod != null))
            crop = new PixelRect(0, 0, sheet.Width, sheet.Height);
        if (key.Asset.Kind == "Npc")
        {
            WorldConfiguration.NpcById.TryGetValue(key.Asset.Id, out var npc);
            var source = npc?.SourceRect ?? default;
            int fallbackHeight = key.Asset.Variant >= 0 ? 55 : sheet.Width * 2;
            crop = new PixelRect(source.X, source.Y,
                Math.Min(source.Width > 0 ? source.Width : sheet.Width, sheet.Width - source.X),
                Math.Min(source.Height > 0 ? source.Height : fallbackHeight, sheet.Height - source.Y));
        }
        // Special frame metadata can extend beyond the decoded sheet (e.g. tile 752).
        if (key.Clip) crop = crop.Intersect(new PixelRect(0, 0, sheet.Width, sheet.Height));
        int width = crop.Width, height = crop.Height;
        if (width <= 0 || height <= 0) return null;
        if (crop.X < 0 || crop.Y < 0 || width > sheet.Width - crop.X || height > sheet.Height - crop.Y) return null;

        // Stitch cells without the transparent frame gaps, preserving variable-height rows.
        var grid = key.Grid;
        int cols = Math.Max(1, grid.Columns), rows = Math.Max(1, grid.Rows);
        width -= (cols - 1) * grid.GapX;
        height -= (rows - 1) * grid.GapY;
        if (width < cols || height < rows || grid.GapX < 0 || grid.GapY < 0) return null;
        var size = new PixelSize(width, height);
        int cellWidth = width / cols, destY = 0;
        var bytes = new byte[width * height * 4];
        for (int row = 0; row < rows; row++)
        {
            int h = grid.Heights?[row] ?? height / rows;
            if (h < 1 || h > height - destY) return null;
            for (int y = 0; y < h; y++, destY++)
            for (int col = 0; col < cols; col++)
            {
                int srcX = crop.X + col * (cellWidth + grid.GapX);
                int srcY = crop.Y + destY + row * grid.GapY;
                Buffer.BlockCopy(sheet.Bytes, (srcY * sheet.Width + srcX) * 4, bytes,
                    (destY * width + col * cellWidth) * 4, cellWidth * 4);
            }
        }
        if (layered && width == 48 && height == 64 && sheet.Extra is { } extra)
        {
            // WPF relics share a pedestal. Pylon crystals only fill holes in the frame.
            bool relic = key.Asset.Id == 617;
            int style = key.Crop.X / 54;
            var source = relic ? new PixelRect(0, style * 50, 48, 48)
                               : new PixelRect((style + 3) * 30, 0, 30, 46);
            if (source.Right <= extra.Width && source.Bottom <= extra.Height)
            {
                for (int y = 0; y < source.Height; y++)
                for (int x = 0; x < source.Width; x++)
                {
                    int dst = (y * width + x + (relic ? 0 : 9)) * 4;
                    int src = ((source.Y + y) * extra.Width + source.X + x) * 4;
                    if (relic || (bytes[dst + 3] == 0 && extra.Pixels[src + 3] != 0))
                        extra.Pixels.AsSpan(src, 4).CopyTo(bytes.AsSpan(dst, 4));
                }
            }
        }
        return (size, bytes);
    }

    private static (PixelSize Size, byte[] Bytes)? TryGet(Key key)
    {
        lock (CacheLock)
        {
            if (!Crops.TryGetValue(key, out var entry)) return null;
            Recent.Remove(entry);
            Recent.AddFirst(entry);
            return (entry.Value.Size, entry.Value.Bytes);
        }
    }

    private static unsafe Bitmap ToBitmap(byte[] bytes, PixelSize size)
    {
        fixed (byte* data = bytes)
            return new Bitmap(PixelFormat.Rgba8888, AlphaFormat.Premul,
                (IntPtr)data, size, new Vector(96, 96), size.Width * 4);
    }

    public static unsafe Bitmap? Load(int id, PixelRect? crop = null)
    {
        using var sheet = Decode(new Asset("Tile", id));
        if (sheet == null) return null;
        var area = crop ?? new PixelRect(0, 0, sheet.Width, sheet.Height);
        if (area.X < 0 || area.Y < 0 || area.Width <= 0 || area.Height <= 0 ||
            area.Right > sheet.Width || area.Bottom > sheet.Height) return null;
        fixed (byte* data = sheet.Bytes)
            return new Bitmap(PixelFormat.Rgba8888, AlphaFormat.Premul,
                (IntPtr)(data + 4 * (area.Y * sheet.Width + area.X)), area.Size, new Vector(96, 96), sheet.Width * 4);
    }

    // Match Terraria's town texture naming, using the same variants as the NPC editor.
    internal static string? TownNpcStyle(int id, int variant)
    {
        if (WorldConfiguration.BestiaryData?.NpcById.TryGetValue(id, out var data) != true || !data.IsTownNpc)
            return null;
        var name = data.BestiaryId switch
        {
            "DD2Bartender" => "Tavernkeep",
            "SantaClaus" => "Santa",
            var n when n.StartsWith("Town", StringComparison.Ordinal) => n[4..],
            var n => n
        };
        var style = WorldConfiguration.NpcById.TryGetValue(id, out var npc) && npc.Variants != null &&
            variant >= 0 && variant < npc.Variants.Count ? npc.Variants[variant] : "Default";
        return $"{name}_{style}";
    }

    private static Sheet? Decode(Asset asset)
    {
        if (asset.Mod != null)
        {
            var mod = AppTextures.OpenMod(asset.Mod, asset.Kind, asset.Name!);
            return mod == null ? null : new Sheet(asset, mod.Width, mod.Height, mod.Pixels, mod);
        }
        if (asset.Id < 0 || (asset.Kind == "Tile" && asset.Id >= WorldConfiguration.TileCount)) return null;
        var prefix = asset.Kind switch { "Tile" => "Tiles", "Npc" => "NPC", _ => asset.Kind };
        var sheet = asset is { Kind: "Npc", Variant: >= 0 } && TownNpcStyle(asset.Id, asset.Variant) is { } style
            ? AppTextures.Open($"TownNPCs/{style}") : null;
        sheet ??= AppTextures.Open($"{prefix}_{asset.Id}");
        if (sheet == null) return null;
        return new Sheet(asset, sheet.Width, sheet.Height, sheet.Pixels, sheet)
        {
            Extra = asset is { Kind: "Tile", Id: 597 or 617 }
                ? AppTextures.Open(asset.Id == 617 ? "Extra_198" : "Extra_181") : null
        };
    }
}
