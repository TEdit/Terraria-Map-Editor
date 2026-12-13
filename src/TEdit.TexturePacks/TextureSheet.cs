using System.Buffers;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;

namespace TEdit.TexturePacks;

/// <summary>A native-size premultiplied RGBA lease. Only the first ByteCount bytes belong to this sheet.</summary>
public sealed class TextureSheet : IDisposable
{
    private byte[]? _pixels;
    public int Width { get; }
    public int Height { get; }
    public int ByteCount => Width * Height * 4;
    public byte[] Pixels => _pixels ?? throw new ObjectDisposedException(nameof(TextureSheet));
    internal Span<byte> Bytes => Pixels.AsSpan(0, ByteCount);
    internal Span<Color> Colors => MemoryMarshal.Cast<byte, Color>(Bytes);

    internal TextureSheet(int width, int height)
    {
        if (width <= 0 || height <= 0 || (long)width * height > TexturePack.MaxPixels)
            throw new InvalidDataException("Invalid texture dimensions.");
        Width = width;
        Height = height;
        _pixels = ArrayPool<byte>.Shared.Rent(ByteCount);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _pixels, null) is { } pixels) ArrayPool<byte>.Shared.Return(pixels);
    }
}
