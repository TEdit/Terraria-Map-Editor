using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using TEdit.Terraria.Loaders;

namespace TEdit.TexturePacks;

/// <summary>Lossless full-size vanilla sheets validated against this launch's XNBs.</summary>
internal sealed class NativeTexturePack
{
    private const uint Magic = 0x31434554; // TEC1
    private readonly Dictionary<string, Sheet> _sheets = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Lazy<HashSet<string>> Eligible = new(() =>
        VanillaTextures.Names(name => JsonDataLoader.GetDataStream(name + ".json"))
            .Select(name => "Images/" + name).ToHashSet(StringComparer.OrdinalIgnoreCase));
    private readonly Dictionary<string, string> _paths = new(StringComparer.OrdinalIgnoreCase);
    public int Count => _sheets.Count;

    internal sealed record Sheet(int Width, int Height, byte[] Digest, byte[] Data)
    {
        public DateTime LastWriteUtc { get; set; }

        public TextureSheet Decode()
        {
            var sheet = new TextureSheet(Width, Height);
            if (BrotliDecoder.TryDecompress(Data, sheet.Bytes, out int written) && written == sheet.ByteCount)
                return sheet;
            sheet.Dispose();
            throw new InvalidDataException("Invalid compressed texture.");
        }

        public static Sheet Encode(TextureSheet sheet, byte[] digest) =>
            new(sheet.Width, sheet.Height, digest, Compress(sheet.Bytes));
    }

    public TextureSheet? Open(string key, string root, Action<string>? log)
    {
        if (!_paths.TryGetValue(key, out string? path))
        {
            if (!Eligible.Value.Contains(key)) return null;
            path = Path.Combine(root, key + ".xnb");
            if (!File.Exists(path)) return null;
        }
        if (_sheets.TryGetValue(key, out var sheet) && File.GetLastWriteTimeUtc(path) == sheet.LastWriteUtc)
        {
            try { return sheet.Decode(); }
            catch (InvalidDataException ex) { log?.Invoke($"Cannot decode {key}: {ex.Message}"); }
        }
        using var input = File.OpenRead(path);
        return XnbTextureReader.Read(key, input);
    }

    public static NativeTexturePack Refresh(string root, string cachePath, Action<string>? log, CancellationToken token,
        out TextureLoadSummary summary)
    {
        var timer = Stopwatch.StartNew();
        var previous = new NativeTexturePack();
        bool invalidCache = false, memoryOnly = false;
        if (File.Exists(cachePath))
        {
            try { previous.Load(cachePath); }
            catch (Exception ex)
            {
                invalidCache = true;
                log?.Invoke($"Ignoring invalid texture cache: {ex.Message}");
                previous._sheets.Clear();
            }
        }

        var pack = new NativeTexturePack();
        var eligible = Eligible.Value;
        // Some Steam filenames have mixed casing, even on case-sensitive volumes.
        var search = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true,
            MatchCasing = MatchCasing.CaseInsensitive, AttributesToSkip = FileAttributes.ReparsePoint };
        string images = Path.Combine(root, "Images");
        if (Directory.Exists(images))
        {
            foreach (string path in Directory.EnumerateFiles(images, "*.xnb", search))
            {
                token.ThrowIfCancellationRequested();
                string key = Path.GetRelativePath(root, path)[..^4].Replace('\\', '/');
                if (eligible.Contains(key)) pack._paths[key] = path;
            }
        }

        var ready = new ConcurrentDictionary<string, Sheet>(StringComparer.OrdinalIgnoreCase);
        int rebuilt = 0;
        var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 4),
            CancellationToken = token };
        Parallel.ForEach(pack._paths, options, entry =>
        {
            var (key, path) = entry;
            try
            {
                using var file = File.OpenRead(path);
                var stamp = File.GetLastWriteTimeUtc(file.SafeFileHandle);
                byte[] digest = SHA256.HashData(file);
                if (!previous._sheets.TryGetValue(key, out var sheet) || !digest.AsSpan().SequenceEqual(sheet.Digest))
                {
                    file.Position = 0;
                    using var decoded = XnbTextureReader.Read(key, file);
                    sheet = Sheet.Encode(decoded, digest);
                    Interlocked.Increment(ref rebuilt);
                }
                sheet.LastWriteUtc = stamp;
                ready[key] = sheet;
            }
            catch (Exception ex)
            {
                // Retry the installed file at lookup time. Never serve an unverified old sheet.
                log?.Invoke($"Skipping texture cache entry {key}: {ex.Message}");
            }
        });

        token.ThrowIfCancellationRequested();
        foreach (var entry in ready) pack._sheets.Add(entry.Key, entry.Value);
        if (rebuilt > 0 || pack.Count != previous.Count)
        {
            try { TextureCacheFile.Write(cachePath, Magic, pack.Save); }
            catch (Exception ex)
            {
                memoryOnly = true;
                log?.Invoke($"Keeping texture cache in memory: {ex.Message}");
            }
        }
        log?.Invoke($"Full texture pack ready. {pack.Count} sheets, {rebuilt} rebuilt in {timer.ElapsedMilliseconds} ms.");
        summary = new(TextureSource.Vanilla, pack.Count, rebuilt, pack._paths.Count - pack.Count, memoryOnly, invalidCache);
        return pack;
    }

    private static byte[] Compress(ReadOnlySpan<byte> data)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(BrotliEncoder.GetMaxCompressedLength(data.Length));
        try
        {
            if (!BrotliEncoder.TryCompress(data, buffer, out int length, quality: 1, window: 22))
                throw new InvalidDataException("Cannot compress texture.");
            return buffer.AsSpan(0, length).ToArray();
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    internal void Add(string key, TextureSheet sheet) =>
        _sheets[key] = Sheet.Encode(sheet, new byte[SHA256.HashSizeInBytes]);

    internal TextureSheet? Decode(string key) => _sheets.GetValueOrDefault(key)?.Decode();

    internal void Save(BinaryWriter writer)
    {
        foreach (var (key, sheet) in _sheets)
        {
            writer.Write(key);
            writer.Write(sheet.Width);
            writer.Write(sheet.Height);
            writer.Write(sheet.Digest);
            writer.Write(sheet.Data.Length);
            writer.Write(sheet.Data);
        }
    }

    private void Load(string path)
    {
        using var reader = TextureCacheFile.Open(path, Magic);
        ReadSheets(reader);
    }

    internal void ReadSheets(BinaryReader reader)
    {
        var stream = reader.BaseStream;
        while (stream.Position < stream.Length)
        {
            string key = reader.ReadString();
            int width = reader.ReadInt32(), height = reader.ReadInt32();
            var digest = reader.ReadBytes(SHA256.HashSizeInBytes);
            int size = reader.ReadInt32();
            if (width <= 0 || height <= 0 || (long)width * height > TexturePack.MaxPixels ||
                size <= 0 || size > stream.Length - stream.Position ||
                size > BrotliEncoder.GetMaxCompressedLength(width * height * 4))
                throw new InvalidDataException("Invalid cached texture.");
            _sheets.Add(key, new Sheet(width, height, digest, reader.ReadBytes(size)));
        }
    }
}
