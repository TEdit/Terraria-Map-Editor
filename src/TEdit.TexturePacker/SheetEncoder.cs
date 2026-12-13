using System.Buffers.Binary;
using System.IO.Compression;
using Microsoft.Xna.Framework;
using TEdit.TexturePacks;

namespace TEdit.TexturePacker;

internal static class SheetEncoder
{
    public static byte[] Encode(Color[] pixels, int width, int height, int scale, out bool exactBlocks)
    {
        int stride = (width + scale - 1) / scale;
        var indices = new ushort[stride * ((height + scale - 1) / scale)];
        var palette = new Dictionary<Color, ushort>();
        bool hasAlpha = false;
        exactBlocks = true;
        int index = 0;
        for (int y = 0; y < height; y += scale)
        for (int x = 0; x < width; x += scale)
        {
            var first = pixels[y * width + x];
            int r = 0, g = 0, b = 0, a = 0;
            for (int dy = y; dy < Math.Min(y + scale, height); dy++)
            for (int dx = x; dx < Math.Min(x + scale, width); dx++)
            {
                var pixel = pixels[dy * width + dx];
                exactBlocks &= pixel == first;
                hasAlpha |= pixel.A != first.A || pixel.A is not (0 or 255);
                r += pixel.R;
                g += pixel.G;
                b += pixel.B;
                a += pixel.A;
            }

            // Average premultiplied pixels first. Index every distinct straight RGB in
            // the sampled sheet, reserving zero for wholly transparent blocks.
            if (a != 0)
            {
                var color = new Color(r * 255 / a, g * 255 / a, b * 255 / a);
                if (!palette.TryGetValue(color, out ushort code))
                {
                    code = checked((ushort)(palette.Count + 1));
                    palette.Add(color, code);
                }
                indices[index] = code;
            }
            index++;
        }

        int start = 3 + palette.Count * 3;
        int alphaOffset = start + TexturePack.IndexBytes(indices.Length, palette.Count);
        var raw = new byte[alphaOffset + (hasAlpha ? pixels.Length : 0)];
        raw[0] = (byte)(scale | (hasAlpha ? 8 : 0));
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(1), (ushort)palette.Count);
        foreach (var (color, code) in palette)
        {
            int pos = 3 + (code - 1) * 3;
            raw[pos] = color.R;
            raw[pos + 1] = color.G;
            raw[pos + 2] = color.B;
        }

        for (int i = 0; i < indices.Length; i++)
        {
            if (palette.Count <= 15)
                raw[start + i / 2] |= (byte)(indices[i] << (4 * (i % 2)));
            else if (palette.Count <= 255)
                raw[start + i] = (byte)indices[i];
            else
                BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(start + i * 2), indices[i]);
        }
        if (hasAlpha)
            for (int i = 0; i < pixels.Length; i++) raw[alphaOffset + i] = pixels[i].A;

        using var result = new MemoryStream();
        using (var compressor = new BrotliStream(result, CompressionLevel.SmallestSize, leaveOpen: true))
            compressor.Write(raw);
        return result.ToArray();
    }
}
