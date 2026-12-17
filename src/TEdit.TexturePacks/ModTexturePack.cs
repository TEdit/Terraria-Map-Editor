using System.Security.Cryptography;
using System.Text;
using SkiaSharp;
using TEdit.Terraria.TModLoader;

namespace TEdit.TexturePacks;

/// <summary>Each installed archive has its own source digest and full-resolution cache.</summary>
internal sealed class ModTexturePack(string path, DateTime stamp, NativeTexturePack pack,
    HashSet<string> categories)
{
    private const uint Magic = 0x334d4554; // TEM3

    private static readonly string[] Categories = ["Tiles", "Walls", "Items"];

    public TextureSheet? Open(string category, string name)
    {
        if (!Categories.Contains(category, StringComparer.OrdinalIgnoreCase) || !File.Exists(path) ||
            File.GetLastWriteTimeUtc(path) != stamp) return null;

        // Match the world's exact name before trying shared sprites. Never try
        // a different mod or borrow an item icon for a tile.
        string prefix = categories.Contains(category) ? category + "/" : "Flat/";
        foreach (string candidate in Candidates(category, name))
            if (pack.Decode(prefix + candidate) is { } sheet) return sheet;
        return null;
    }

    private static IEnumerable<string> Candidates(string category, string name)
    {
        yield return name;
        if (category.Equals("Tiles", StringComparison.OrdinalIgnoreCase))
        {
            yield return name + "Tile";
            yield return name + "Block";
            if (name.EndsWith("Tile", StringComparison.Ordinal)) yield return name[..^4];
            if (name.EndsWith("Block", StringComparison.Ordinal)) yield return name[..^5];
            if (name.StartsWith("Hostile", StringComparison.Ordinal) || name.StartsWith("Draedon", StringComparison.Ordinal))
                yield return "Player" + name[7..];
        }
        else if (category.Equals("Walls", StringComparison.OrdinalIgnoreCase))
        {
            if (name.StartsWith("Unsafe", StringComparison.OrdinalIgnoreCase)) yield return name[6..];
            else if (name.StartsWith("Safe", StringComparison.OrdinalIgnoreCase)) yield return name[4..];
        }
    }

    private static string? Category(string file)
    {
        foreach (string part in file.Split('/', '\\'))
            if (Categories.Contains(part, StringComparer.OrdinalIgnoreCase)) return part;
        return null;
    }

    public static Dictionary<string, ModTexturePack> Build(string[] roots, string directory,
        Action<string>? log, CancellationToken token, out int skipped)
    {
        skipped = 0;
        var result = new Dictionary<string, ModTexturePack>(StringComparer.OrdinalIgnoreCase);
        var search = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true,
            MaxRecursionDepth = 2, AttributesToSkip = FileAttributes.ReparsePoint, MatchCasing = MatchCasing.CaseInsensitive };
        foreach (var root in roots)
        {
            if (!Directory.Exists(root)) continue;
            // Prefer a direct installation, then the newest workshop version in this root.
            var files = Directory.EnumerateFiles(root, "*.tmod", search)
                .OrderByDescending(f => Path.GetDirectoryName(f) == root)
                .ThenByDescending(f => Version.TryParse(Path.GetFileName(Path.GetDirectoryName(f)), out var version) ? version : null);
            foreach (string file in files)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    using var source = File.OpenRead(file);
                    var archive = TmodTextureExtractor.Open(file);
                    if (result.ContainsKey(archive.ModName)) continue;
                    var stamp = File.GetLastWriteTimeUtc(source.SafeFileHandle);
                    byte[] digest = SHA256.HashData(source);
                    string id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(archive.ModName)));
                    string cache = Path.Combine(directory, "Mods", id + ".tcache");
                    var categories = archive.ListAllFiles()
                        .Where(f => f.EndsWith(".rawimg", StringComparison.OrdinalIgnoreCase) ||
                                    f.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                        .Select(Category).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
                    var pack = Load(cache, digest, log) ?? Create(cache, archive, categories, digest, log, token);
                    result.Add(archive.ModName, new ModTexturePack(file, stamp, pack, categories));
                    log?.Invoke($"{archive.ModName} texture pack ready. {pack.Count} sheets.");
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    skipped++;
                    log?.Invoke($"Cannot cache {file}: {ex.Message}");
                }
            }
        }
        return result;
    }

    private static NativeTexturePack? Load(string cache, byte[] digest, Action<string>? log)
    {
        if (!File.Exists(cache)) return null;
        try
        {
            using var reader = TextureCacheFile.Open(cache, Magic);
            if (!reader.ReadBytes(digest.Length).AsSpan().SequenceEqual(digest)) return null;
            var pack = new NativeTexturePack();
            pack.ReadSheets(reader);
            return pack;
        }
        catch (Exception ex)
        {
            log?.Invoke($"Ignoring invalid mod cache: {ex.Message}");
            return null;
        }
    }

    private static NativeTexturePack Create(string cache, TmodTextureExtractor archive, HashSet<string> categories, byte[] digest,
        Action<string>? log, CancellationToken token)
    {
        var pack = new NativeTexturePack();
        void Add(string category, Dictionary<string, ExtractedTexture> textures)
        {
            foreach (var (name, texture) in textures)
            {
                token.ThrowIfCancellationRequested();
                string source = Category(texture.SourcePath) ?? "Flat";
                if (!source.Equals(category, StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    using var sheet = Decode(texture);
                    if (sheet != null) pack.Add(category + "/" + name, sheet);
                }
                catch (Exception ex) { log?.Invoke($"Skipping {texture.SourcePath}: {ex.Message}"); }
            }
        }

        // For an absent category the existing extractor scans the whole archive.
        // Keep uncategorized sprites (e.g. Components/ or Stations/) once and
        // exclude images already assigned to any standard category.
        bool scannedFlat = false;
        void Collect(string category, Func<Dictionary<string, ExtractedTexture>> extract)
        {
            if (categories.Contains(category)) Add(category, extract());
            else if (!scannedFlat)
            {
                Add("Flat", extract());
                scannedFlat = true;
            }
        }
        Collect("Tiles", archive.ExtractTileTextures);
        Collect("Walls", archive.ExtractWallTextures);
        Collect("Items", archive.ExtractItemTextures);
        token.ThrowIfCancellationRequested();
        try
        {
            TextureCacheFile.Write(cache, Magic, writer =>
            {
                writer.Write(digest);
                pack.Save(writer);
            });
        }
        catch (Exception ex) { log?.Invoke($"Keeping mod cache in memory: {ex.Message}"); }
        return pack;
    }

    private static TextureSheet? Decode(ExtractedTexture texture)
    {
        var dimensions = TmodTextureExtractor.ReadTextureDimensions(texture.Data, texture.IsRawImg);
        if (dimensions is not { } size || (long)size.Width * size.Height > TexturePack.MaxPixels) return null;
        var sheet = new TextureSheet(size.Width, size.Height);
        try
        {
            if (texture.IsRawImg)
            {
                int header = BitConverter.ToInt32(texture.Data) == 1 ? 12 : 8;
                texture.Data.AsSpan(header, sheet.ByteCount).CopyTo(sheet.Bytes);
            }
            else
            {
                var info = new SKImageInfo(size.Width, size.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
                using var image = SKBitmap.Decode(texture.Data, info);
                if (image == null) throw new InvalidDataException("Invalid PNG.");
                image.GetPixelSpan().CopyTo(sheet.Bytes);
            }
            XnbTextureReader.ApplyTransparency(sheet.Colors);
            return sheet;
        }
        catch
        {
            sheet.Dispose();
            throw;
        }
    }
}
