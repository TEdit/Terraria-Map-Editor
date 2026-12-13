/*
Copyright (c) 2024 RussDev7
This source is subject to the Microsoft Public License.
See http://www.microsoft.com/opensource/licenses.mspx#Ms-PL.
All other rights reserved.
THIS CODE AND INFORMATION IS PROVIDED "AS IS" WITHOUT WARRANTY OF ANY KIND,
EITHER EXPRESSED OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE IMPLIED
WARRANTIES OF MERCHANTABILITY AND/OR FITNESS FOR A PARTICULAR PURPOSE.
*/

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Xml.Linq;
using SkiaSharp;
using TEdit.Editor.Clipboard;
using TEdit.Terraria;

namespace TEdit5.Services.Plugins;

internal readonly record struct MapMaterial(bool Wall, ushort Id, int Style, byte Paint, SKColor Color, bool Safe)
{
    public static MapMaterial[] Read(string path) => XDocument.Load(path).Descendants()
        .Where(e => e.Name == "Tile" || e.Name == "Wall")
        .Select(e => new MapMaterial(e.Name == "Wall", checked((ushort)(int)e.Attribute("Id")!),
            (int?)e.Attribute("SubID") ?? 0, checked((byte)(int)e.Attribute("Paint")!),
            SKColor.Parse((string)e.Attribute("Color")!), (bool)e.Attribute("BuildSafe")!)).ToArray();

    public static MapMaterial[] Filter(IEnumerable<MapMaterial> all, bool tiles, bool walls, bool safe, bool unique)
    {
        var selected = all.Where(m => (m.Wall ? walls : tiles) && (!safe || m.Safe) &&
            (m.Wall || m.Id != (ushort)TileType.Platform || m.Style != 1));
        return (unique ? selected.DistinctBy(m => m.Color) : selected).ToArray();
    }

    public void Place(ClipboardBuffer schematic, int x, int y)
    {
        if (Wall)
        {
            schematic.Tiles[x, y] = new Tile { Wall = Id, WallColor = Paint };
            return;
        }

        int row = (TileType)Id switch
        {
            TileType.Traps when Style == 2 => 5,
            TileType.Traps or TileType.LogicGate or TileType.LogicSensor => Style,
            _ => 0
        };
        var tile = new Tile { Type = Id, IsActive = true, TileColor = Paint, V = (short)(row * 18) };
        schematic.Tiles[x, y] = tile;
        if (Id == (ushort)TileType.LogicSensor)
            schematic.TileEntities.Add(TileEntity.CreateForTile(tile, x, y, schematic.TileEntities.Count));
    }
}

internal enum PixelSampling { Nearest, Bilinear, Bicubic, Lanczos, Hermite, Spline, Gaussian }

internal record PixelArtOptions(int Spacing = 4, PixelSampling Sampling = PixelSampling.Bilinear,
    int LanczosA = 3, double Sigma = 1, int QuarterTurns = 0, bool Mirror = false, bool Backdrop = false,
    SKColor? Grid = null, int OffsetX = 0, int OffsetY = 0, bool GenerateSchematic = false)
{
    private (int X, int Y) Rotate(int x, int y, int width, int height)
    {
        (int a, int b) = QuarterTurns switch
        {
            1 => (height - 1 - y, x),
            2 => (width - 1 - x, height - 1 - y),
            3 => (y, width - 1 - x),
            _ => (x, y)
        };
        return (Mirror ? (QuarterTurns % 2 == 0 ? width : height) - 1 - a : a, b);
    }

    public PixelArtResult Convert(SKBitmap source, MapMaterial[] palette, CancellationToken token,
        IProgress<int>? progress = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Spacing);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(LanczosA);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Sigma);
        if (palette.Length == 0) throw new ArgumentException(nameof(palette));
        token.ThrowIfCancellationRequested();
        int w = source.Width, h = source.Height;
        int cols = (w + Spacing - 1) / Spacing, rows = (h + Spacing - 1) / Spacing;
        bool swap = QuarterTurns % 2 != 0;
        int width = swap ? rows : cols, height = swap ? cols : rows;
        int outWidth = swap ? h : w;
        // WPF exports include a one-tile trailing border.
        var schematic = GenerateSchematic ? new ClipboardBuffer(new(width + 1, height + 1)) : null;
        var pixels = source.Pixels;
        var output = new SKColor[pixels.Length];
        var lookups = new Dictionary<SKColor, MapMaterial>();
        int blocks = 0, done = 0;
        for (int x = 0; x < w; x += Spacing)
        for (int y = 0; y < h; y += Spacing)
        {
            token.ThrowIfCancellationRequested();
            var color = Sample(pixels, w, h, x, y);
            if (color.Alpha != 0)
            {
                if (!lookups.TryGetValue(color, out var match))
                {
                    match = Closest(color, palette);
                    if (lookups.Count < 65536) lookups.Add(color, match);
                }
                color = match.Color;
                if (schematic != null)
                {
                    var (sx, sy) = Rotate(x / Spacing, y / Spacing, cols, rows);
                    match.Place(schematic, sx, sy);
                }
                blocks++;
            }
            for (int j = y; j < Math.Min(y + Spacing, h); j++)
            for (int i = x; i < Math.Min(x + Spacing, w); i++)
            {
                var (px, py) = Rotate(i, j, w, h);
                output[px + py * outWidth] = Grid is { } grid &&
                    ((i >= OffsetX && (i - OffsetX) % Spacing == 0) || (j >= OffsetY && (j - OffsetY) % Spacing == 0))
                        ? grid : color;
            }
            if (++done % Math.Max(1, cols * rows / 100) == 0)
                progress?.Report((int)(done * 100L / (cols * rows)));
        }
        progress?.Report(100);
        return new(new SKBitmap(outWidth, swap ? w : h) { Pixels = output }, schematic, width, height, blocks);
    }

    private static MapMaterial Closest(SKColor color, MapMaterial[] palette)
    {
        int best = int.MaxValue;
        MapMaterial match = default;
        foreach (var m in palette)
        {
            int distance = Math.Abs(m.Color.Red - color.Red) + Math.Abs(m.Color.Green - color.Green) +
                Math.Abs(m.Color.Blue - color.Blue);
            if (distance >= best) continue;
            match = m;
            if ((best = distance) == 0) break;
        }
        return match;
    }

    private SKColor Sample(SKColor[] source, int w, int h, int x, int y)
    {
        // The WPF cubic and Hermite kernels at integral coordinates have a single nonzero tap.
        int radius = (int)Math.Ceiling(3 * Sigma);
        (int from, int to) = Sampling switch
        {
            PixelSampling.Nearest => (Spacing / 2, Spacing / 2),
            PixelSampling.Bilinear => (0, Spacing - 1),
            PixelSampling.Lanczos => (1 - LanczosA, LanczosA),
            PixelSampling.Spline => (-1, 2),
            PixelSampling.Gaussian => (-radius, radius),
            _ => (0, 0)
        };
        double r = 0, g = 0, b = 0, sum = 0;
        for (int i = from; i <= to; i++)
        for (int j = from; j <= to; j++)
        {
            if (Sampling == PixelSampling.Bilinear && (x + i >= w || y + j >= h)) continue;
            var c = source[Math.Clamp(x + i, 0, w - 1) + w * Math.Clamp(y + j, 0, h - 1)];
            if (c.Alpha == 0)
            {
                if (!Backdrop) continue;
                c = SKColors.Lime;
            }
            double weight = Sampling switch
            {
                PixelSampling.Gaussian => Math.Exp(-(i * i + j * j) / (2 * Sigma * Sigma)) / (2 * Math.PI * Sigma * Sigma),
                PixelSampling.Lanczos => Lanczos(i) * Lanczos(j),
                PixelSampling.Spline => Spline(i) * Spline(j),
                _ => 1
            };
            sum += weight;
            r += weight * c.Red;
            g += weight * c.Green;
            b += weight * c.Blue;
        }
        static byte Clamp(double channel) => (byte)Math.Clamp(channel, 0, 255);
        return sum == 0 ? default : new(Clamp(r / sum), Clamp(g / sum), Clamp(b / sum));
    }

    private double Lanczos(int i)
    {
        if (i == 0) return 1;
        double v = Math.PI * i / Spacing;
        return LanczosA * Math.Sin(v) * Math.Sin(v / LanczosA) / (v * v);
    }

    private double Spline(int i)
    {
        double x = Math.Abs((double)i / Spacing);
        return x <= 1 ? 1 - 2 * x * x + x * x * x : x < 2 ? 4 - 8 * x + 5 * x * x - x * x * x : 0;
    }
}

internal record PixelArtResult(SKBitmap Image, ClipboardBuffer? Schematic, int Width, int Height, int Blocks) : IDisposable
{
    public void Dispose() => Image.Dispose();

    public void SaveImage(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext != ".bmp")
        {
            using var data = Image.Encode(ext is ".jpg" or ".jpeg" ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png, 100)
                ?? throw new InvalidDataException();
            using var stream = File.Create(path);
            data.SaveTo(stream);
            return;
        }

        // Skia decodes BMP but does not provide a BMP encoder. Write uncompressed BGRX rows.
        using var writer = new BinaryWriter(File.Create(path));
        int bytes = checked(Image.Width * Image.Height * 4);
        writer.Write((ushort)0x4d42);
        writer.Write(checked(bytes + 54));
        writer.Write(0);
        writer.Write(54);
        writer.Write(40);
        writer.Write(Image.Width);
        writer.Write(Image.Height);
        writer.Write((ushort)1);
        writer.Write((ushort)32);
        writer.Write(0);
        writer.Write(bytes);
        writer.Write(new byte[16]);
        var pixels = Image.Pixels;
        for (int y = Image.Height - 1; y >= 0; y--)
        for (int x = 0; x < Image.Width; x++)
            writer.Write((uint)pixels[x + Image.Width * y]);
    }
}
