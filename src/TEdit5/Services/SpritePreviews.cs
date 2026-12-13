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
    private readonly record struct Key(Asset Asset, PixelRect Crop);
    private static readonly Dictionary<Key, LinkedListNode<(Key Key, PixelSize Size, byte[] Bytes)>> Crops = [];
    private static readonly LinkedList<(Key Key, PixelSize Size, byte[] Bytes)> Recent = new();
    private static readonly SemaphoreSlim Decoder = new(1);
    private static Sheet? _active;
    internal static int CachedBytes { get; private set; }
    internal static int SheetsDecoded { get; private set; }

    private sealed record Sheet(Asset Asset, int Width, int Height, byte[] Bytes, IDisposable owner) : IDisposable
    {
        public void Dispose() => owner.Dispose();
    }

    public static async ValueTask<Bitmap?> ThumbnailAsync(SpriteItem sprite, CancellationToken cancellation)
    {
        Dispatcher.UIThread.VerifyAccess();
        cancellation.ThrowIfCancellationRequested();
        if (sprite.Tile >= WorldConfiguration.TileProperties.Count || sprite.Tile >= WorldConfiguration.TileCount) return null;
        var tile = WorldConfiguration.TileProperties[sprite.Tile];
        int width = sprite.SizeTiles.X * sprite.SizePixelsInterval.X - tile.FrameGap.X;
        int height = sprite.SizeTiles.Y * sprite.SizePixelsInterval.Y - tile.FrameGap.Y;
        if (width <= 0 || height <= 0) return null;
        var uv = TileProperty.GetRenderUV(sprite.Tile, sprite.UV.X, sprite.UV.Y);
        var crop = new PixelRect(uv.X, uv.Y, width, height);
        return await GetAsync(new Key(new Asset("Tile", sprite.Tile), crop), cancellation);
    }

    public static ValueTask<Bitmap?> PreviewAsync(string kind, int id, int u, int v, CancellationToken cancellation, int variant = -1)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (id < 0 || (id == 0 && kind != "Tile")) return ValueTask.FromResult<Bitmap?>(null);
        PixelRect crop;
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
                crop = new PixelRect(uv.X, uv.Y, Math.Max(1, size.X * (tile.TextureGrid.X + tile.FrameGap.X) - tile.FrameGap.X),
                    Math.Max(1, size.Y * (tile.TextureGrid.Y + tile.FrameGap.Y) - tile.FrameGap.Y));
                break;
            default:
                return ValueTask.FromResult<Bitmap?>(null);
        }
        return GetAsync(new Key(new Asset(kind, id, kind == "Npc" ? variant : -1), crop), cancellation);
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
            var crop = key.Crop;
            if (key.Asset.Kind == "Item" || (key.Asset.Mod != null && crop == default))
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
            int width = crop.Width, height = crop.Height;
            if (width <= 0 || height <= 0) return null;
            if (crop.X < 0 || crop.Y < 0 || width > sheet.Width - crop.X || height > sheet.Height - crop.Y) return null;

            int stride = width * 4;
            var bytes = new byte[stride * height];
            for (int y = 0; y < height; y++)
                Buffer.BlockCopy(sheet.Bytes, ((crop.Y + y) * sheet.Width + crop.X) * 4, bytes, y * stride, stride);

            lock (CacheLock)
            {
                if (generation != _generation) return null;
                if (bytes.Length > CropBudget) return (crop.Size, bytes);
                while (CachedBytes + bytes.Length > CropBudget || Crops.Count >= 4096)
                {
                    var oldest = Recent.Last!.Value;
                    Recent.RemoveLast();
                    Crops.Remove(oldest.Key);
                    CachedBytes -= oldest.Bytes.Length;
                }
                Crops.Add(key, Recent.AddFirst((key, crop.Size, bytes)));
                CachedBytes += bytes.Length;
            }
            return (crop.Size, bytes);
        }
        finally
        {
            lock (CacheLock)
            {
                if (generation == _generation && sheet?.Bytes.Length <= SheetBudget) _active = sheet;
                else sheet?.Dispose();
            }
            Decoder.Release();
        }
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
        return sheet == null ? null : new Sheet(asset, sheet.Width, sheet.Height, sheet.Pixels, sheet);
    }
}
