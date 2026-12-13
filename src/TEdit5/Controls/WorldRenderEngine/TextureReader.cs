using System;
using System.Buffers;
using System.IO;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;

namespace TEdit5.Controls.WorldRenderEngine;

internal static class TextureReader
{
    internal sealed record Sheet(int Width, int Height, byte[] Pixels, int ByteCount) : IDisposable
    {
        public void Dispose() => ArrayPool<byte>.Shared.Return(Pixels);
    }

    public static Sheet? Decode(ContentManager manager, string path)
    {
        using var stream = File.OpenRead(path);
        using var reader = Open(manager, stream);
        if (!ReadHeader(reader, out int width, out int height, out int size)) return null;
        var pixels = ArrayPool<byte>.Shared.Rent(size);
        try
        {
            ReadPixels(reader, pixels.AsSpan(0, size));
            return new Sheet(width, height, pixels, size);
        }
        catch
        {
            ArrayPool<byte>.Shared.Return(pixels);
            throw;
        }
    }

    // MonoGame 3.8.6.1 exposes XNB decompression only inside ContentManager. Isolate this
    // version-sensitive hook here to decode and color-key each sheet before its single GPU upload.
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "GetContentReaderFromXnb")]
    private static extern ContentReader ReadXnb(ContentManager manager, string name, Stream input,
        BinaryReader reader, Action<IDisposable>? register);

    public static ContentReader Open(ContentManager manager, Stream input)
    {
        using var header = new BinaryReader(input, System.Text.Encoding.UTF8, leaveOpen: true);
        return ReadXnb(manager, "texture", input, header, null);
    }

    public static bool ReadHeader(ContentReader reader, out int width, out int height, out int size)
    {
        width = height = size = 0;
        if (reader.Read7BitEncodedInt() != 1 ||
            !reader.ReadString().StartsWith("Microsoft.Xna.Framework.Content.Texture2DReader,", StringComparison.Ordinal))
            return false;
        reader.ReadInt32(); // reader version
        if (reader.Read7BitEncodedInt() != 0 || reader.Read7BitEncodedInt() != 1 ||
            reader.ReadInt32() != (int)SurfaceFormat.Color) return false;
        width = reader.ReadInt32();
        height = reader.ReadInt32();
        if (reader.ReadInt32() < 1) return false;
        size = reader.ReadInt32();
        return width is > 0 and <= 16384 && height is > 0 and <= 16384 && size == (long)width * height * 4;
    }

    public static void ReadPixels(ContentReader reader, Span<byte> rgba)
    {
        reader.BaseStream.ReadExactly(rgba);
        var colors = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, Color>(rgba);
        var key = new Color(247, 119, 249);
        foreach (ref var color in colors)
            if (color == key || color == Color.Magenta) color = Color.Transparent;
    }
}
