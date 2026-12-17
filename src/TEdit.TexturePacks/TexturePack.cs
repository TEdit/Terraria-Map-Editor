using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using Microsoft.Xna.Framework;

namespace TEdit.TexturePacks;

/// <summary>Random access to independently compressed vanilla sheets. No graphics device required.</summary>
internal sealed class TexturePack
{
    public const string FileName = "Vanilla.tpack";
    public const uint Magic = 0x32504554; // TEP2
    public const int MaxPixels = 32 * 1024 * 1024;
    private readonly byte[] _data;
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    public int Count => _entries.Count;
    private readonly record struct Entry(int Width, int Height, int Offset, int Length);

    // Code zero is transparent. All other codes are local to this sheet.
    public static int IndexBytes(int samples, int colors) =>
        colors <= 15 ? (samples + 1) / 2 : colors <= 255 ? samples : samples * 2;

    public TexturePack(byte[] data)
    {
        _data = data;
        using var stream = new MemoryStream(data, writable: false);
        using var header = new BinaryReader(stream);
        if (header.ReadUInt32() != Magic) throw new InvalidDataException("Unknown texture pack.");
        int index = header.ReadInt32();
        if (index <= 8 || index >= data.Length) throw new InvalidDataException("Invalid texture index.");
        stream.Position = index;
        using var compressed = new BrotliStream(stream, CompressionMode.Decompress);
        using var reader = new BinaryReader(compressed);
        int offset = 8;
        while (offset < index)
        {
            int nameLength = reader.ReadByte();
            string name = Encoding.UTF8.GetString(reader.ReadBytes(nameLength));
            int width = reader.ReadUInt16(), height = reader.ReadUInt16();
            int length = reader.Read7BitEncodedInt();
            if (width == 0 || height == 0 || (long)width * height > MaxPixels ||
                length <= 0 || length > index - offset ||
                !_entries.TryAdd(name, new Entry(width, height, offset, length)))
                throw new InvalidDataException("Invalid texture entry.");
            offset += length;
        }
        if (compressed.ReadByte() != -1) throw new InvalidDataException("Unexpected texture index data.");
    }

    public bool TryRead(string path, out int width, out int height, out Color[] pixels)
    {
        width = height = 0;
        pixels = [];
        if (!_entries.TryGetValue(path.Replace('\\', '/'), out var entry)) return false;

        width = entry.Width;
        height = entry.Height;
        pixels = new Color[width * height];
        Decode(entry, pixels);
        return true;
    }

    public TextureSheet? Open(string key)
    {
        if (!_entries.TryGetValue(key, out var entry)) return null;
        var sheet = new TextureSheet(entry.Width, entry.Height);
        try
        {
            sheet.Bytes.Clear(); // Transparent runs may be skipped while expanding.
            Decode(entry, sheet.Colors);
            return sheet;
        }
        catch
        {
            sheet.Dispose();
            throw;
        }
    }

    private void Decode(Entry entry, Span<Color> pixels)
    {
        int width = entry.Width, height = entry.Height;
        using var source = new MemoryStream(_data, entry.Offset, entry.Length, writable: false);
        using var stream = new BrotliStream(source, CompressionMode.Decompress);
        int flags = stream.ReadByte();
        int scale = flags & 7;
        bool hasAlpha = (flags & 8) != 0;
        if (scale is not (1 or 2 or 4) || flags > 15)
            throw new InvalidDataException("Invalid texture scale.");

        Span<byte> size = stackalloc byte[2];
        stream.ReadExactly(size);
        int count = BinaryPrimitives.ReadUInt16LittleEndian(size);
        var rgb = new byte[count * 3];
        stream.ReadExactly(rgb);
        var palette = new Color[count + 1];
        for (int i = 0; i < count; i++)
            palette[i + 1] = new Color(rgb[i * 3], rgb[i * 3 + 1], rgb[i * 3 + 2]);

        int stride = (width + scale - 1) / scale;
        int samples = stride * ((height + scale - 1) / scale);
        var indices = new byte[IndexBytes(samples, count)];
        stream.ReadExactly(indices);
        var alpha = hasAlpha ? new byte[width * height] : Array.Empty<byte>();
        stream.ReadExactly(alpha);
        if (stream.ReadByte() != -1) throw new InvalidDataException("Unexpected texture data.");

        // Expand before upload so frame rectangles, gutters and preview crops use native coordinates.
        int sample = 0;
        for (int y = 0; y < height; y += scale)
        for (int x = 0; x < width; x += scale)
        {
            int code = count switch
            {
                <= 15 => (indices[sample / 2] >> (4 * (sample % 2))) & 15,
                <= 255 => indices[sample],
                _ => BinaryPrimitives.ReadUInt16LittleEndian(indices.AsSpan(sample * 2))
            };
            sample++;
            if (code > count) throw new InvalidDataException("Invalid palette index.");
            if (code == 0) continue;
            var color = palette[code];
            for (int dy = y; dy < Math.Min(y + scale, height); dy++)
            for (int dx = x; dx < Math.Min(x + scale, width); dx++)
            {
                int p = dy * width + dx;
                pixels[p] = hasAlpha && alpha[p] != 255
                    ? Color.FromNonPremultiplied(color.R, color.G, color.B, alpha[p])
                    : color;
            }
        }
    }
}
