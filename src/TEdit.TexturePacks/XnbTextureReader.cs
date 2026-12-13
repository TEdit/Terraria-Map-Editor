using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;

namespace TEdit.TexturePacks;

internal static class XnbTextureReader
{
    private static readonly object LzxInitialization = new();
    private static volatile bool _lzxReady;

    // MonoGame 3.8.6.1 LzxDecoder publishes static extra_bits and position_base
    // before populating them. Concurrent first use can corrupt every subsequent read.
    private static ContentReader Open(ContentManager manager, string name, Stream input, BinaryReader header)
    {
        if (_lzxReady) return ReadXnb(manager, name, input, header, null);
        lock (LzxInitialization)
        {
            long start = input.Position;
            input.Position = start + 5;
            bool lzx = (header.ReadByte() & 0x80) != 0;
            input.Position = start;
            var reader = ReadXnb(manager, name, input, header, null);
            if (lzx) _lzxReady = true;
            return reader;
        }
    }

    public static TextureSheet Read(string name, Stream input)
    {
        using var manager = new ContentManager(new GameServiceContainer());
        using var header = new BinaryReader(input, Encoding.UTF8, leaveOpen: true);
        using var reader = Open(manager, name, input, header);
        if (reader.Read7BitEncodedInt() != 1 ||
            !reader.ReadString().StartsWith("Microsoft.Xna.Framework.Content.Texture2DReader,", StringComparison.Ordinal))
            throw new InvalidDataException($"Not a Texture2D: {name}");
        reader.ReadInt32(); // reader version
        if (reader.Read7BitEncodedInt() != 0 || reader.Read7BitEncodedInt() != 1 ||
            reader.ReadInt32() != (int)SurfaceFormat.Color)
            throw new InvalidDataException($"Unsupported texture format: {name}");
        int width = reader.ReadInt32(), height = reader.ReadInt32();
        if (width <= 0 || height <= 0 || (long)width * height > TexturePack.MaxPixels ||
            reader.ReadInt32() < 1 || reader.ReadInt32() != width * height * 4)
            throw new InvalidDataException($"Invalid dimensions: {name} ({width}x{height})");
        var sheet = new TextureSheet(width, height);
        try
        {
            reader.BaseStream.ReadExactly(sheet.Bytes);
            ApplyTransparency(sheet.Colors);
            return sheet;
        }
        catch
        {
            sheet.Dispose();
            throw;
        }
    }

    internal static void ApplyTransparency(Span<Color> pixels)
    {
        var key = new Color(247, 119, 249);
        foreach (ref var pixel in pixels)
            if (pixel == Color.Magenta || pixel == key) pixel = Color.Transparent;
    }

    // MonoGame 3.8.6.1 handles XNB decompression here, before any GPU upload.
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "GetContentReaderFromXnb")]
    static extern ContentReader ReadXnb(ContentManager manager, string name, Stream input,
        BinaryReader reader, Action<IDisposable>? register);
}
