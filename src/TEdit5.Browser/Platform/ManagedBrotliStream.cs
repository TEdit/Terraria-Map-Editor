using System;
using System.IO;
using System.IO.Compression;

namespace TEdit5.Platform;

/// <summary>
/// Decompresses the rest of a stream at once. BrotliSharpLib has a stream class, but in WebAssembly it never
/// returns when a longer read follows a single-byte read, which is how the texture pack reads.
/// </summary>
internal sealed class ManagedBrotliStream : MemoryStream
{
    public ManagedBrotliStream(Stream source, CompressionMode mode) : base(Decompress(source, mode), writable: false) { }

    private static byte[] Decompress(Stream source, CompressionMode mode)
    {
        if (mode != CompressionMode.Decompress) throw new NotSupportedException();
        using var copy = new MemoryStream();
        source.CopyTo(copy);
        return BrotliSharpLib.Brotli.DecompressBuffer(copy.GetBuffer(), 0, (int)copy.Length);
    }
}
