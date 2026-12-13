using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TEdit.Render;
using Shouldly;

namespace TEdit.Tests.Render;

public class WorldGridTests
{
    private const int PixelsPerTile = 16;

    // ── The texture the renderer draws from ──

    [Test]
    public void DefaultGrid_MatchesTextureLinesAndAccents()
    {
        var ink = LoadGridAlpha(out int size);
        size.ShouldBe(WorldGrid.TextureTiles * PixelsPerTile);

        for (int boundary = 1; boundary <= WorldGrid.TextureTiles; boundary++)
        {
            // grid.png draws boundary b in the last pixel column/row of tile b - 1.
            int px = boundary * PixelsPerTile - 1;
            int column = Enumerable.Range(0, size).Count(y => ink[px, y]);
            int row = Enumerable.Range(0, size).Count(x => ink[x, px]);
            bool accent = WorldGrid.IsAccent(boundary, WorldGrid.DefaultSpacing, WorldGrid.DefaultOffset);

            (column > 0).ShouldBeTrue($"no vertical line on boundary {boundary}");
            (row > 0).ShouldBeTrue($"no horizontal line on boundary {boundary}");
            (column == size).ShouldBe(accent);
            (row == size).ShouldBe(accent);
        }
    }

    [Test]
    public void LineStrips_RepeatSeamlesslyPerTile()
    {
        // Custom spacing draws lines from the first 48 px of column/row 15 (dashed) and 63 (solid).
        var ink = LoadGridAlpha(out _);
        const int strip = 3 * PixelsPerTile;
        for (int i = 0; i < strip; i++)
        {
            int inTile = i % PixelsPerTile;
            ink[15, i].ShouldBe(ink[15, inTile]);
            ink[i, 15].ShouldBe(ink[inTile, 15]);
            ink[63, i].ShouldBeTrue();
            ink[i, 63].ShouldBeTrue();
        }
        Enumerable.Range(0, PixelsPerTile).Select(y => ink[15, y]).ShouldContain(false);
    }

    // ── Coordinate math ──

    [Test]
    [Arguments(0, 1, 0, 0)]
    [Arguments(5, 1, 0, 5)]
    [Arguments(5, 4, 0, 8)]
    [Arguments(8, 4, 0, 8)]
    [Arguments(5, 4, 1, 5)]
    [Arguments(6, 4, 1, 9)]
    [Arguments(0, 10, -3, 7)]
    [Arguments(-5, 4, 0, -4)]
    [Arguments(-5, 3, 2, -4)]
    [Arguments(100, 256, 255, 255)]
    public void FirstLineAtOrAfter_ReturnsNearestAlignedBoundary(int boundary, int spacing, int offset, int expected)
    {
        WorldGrid.FirstLineAtOrAfter(boundary, spacing, offset).ShouldBe(expected);
    }

    [Test]
    [Arguments(1, 0)]
    [Arguments(3, -2)]
    [Arguments(5, 7)]
    [Arguments(16, -15)]
    [Arguments(256, 255)]
    public void Lines_StayOnWorldBoundariesWhilePanning(int spacing, int offset)
    {
        const int worldWidth = 600;
        var all = Enumerable.Range(1, worldWidth)
            .Where(b => ((b - offset) % spacing + spacing) % spacing == 0)
            .ToList();

        // Any view [left, right) must show exactly the world's lines inside it, whatever the pan position.
        for (int left = 0; left < 300; left += 7)
        {
            int right = left + 123;
            var shown = new List<int>();
            for (int b = WorldGrid.FirstLineAtOrAfter(left + 1, spacing, offset); b <= right; b += spacing)
                shown.Add(b);
            shown.ShouldBe(all.Where(b => b > left && b <= right));
        }
    }

    [Test]
    public void Accents_AreEveryFourthLineCountedFromTheOffset()
    {
        // spacing 3, offset -2 → lines at ..., -2, 1, 4, 7, 10 ...; accents at -2, 10, 22, ...
        WorldGrid.IsAccent(-2, 3, -2).ShouldBeTrue();
        WorldGrid.IsAccent(1, 3, -2).ShouldBeFalse();
        WorldGrid.IsAccent(4, 3, -2).ShouldBeFalse();
        WorldGrid.IsAccent(7, 3, -2).ShouldBeFalse();
        WorldGrid.IsAccent(10, 3, -2).ShouldBeTrue();
        WorldGrid.IsAccent(-14, 3, -2).ShouldBeTrue();

        // Accents follow the offset, not the world origin.
        WorldGrid.IsAccent(5, 5, 5).ShouldBeTrue();
        WorldGrid.IsAccent(5, 5, 0).ShouldBeFalse();
    }

    [Test]
    public void TextureRepeats_StartOnAccentLinesAroundEveryTile()
    {
        for (int offset = WorldGrid.MinOffset; offset <= WorldGrid.MaxOffset; offset += 17)
        {
            for (int tile = 0; tile < 200; tile += 3)
            {
                int start = WorldGrid.TextureRepeatStart(tile, offset);
                (tile - start).ShouldBeInRange(0, WorldGrid.TextureTiles - 1);
                // The texture's solid lines are at start + 4k; they must be the accent lines of the one-tile grid.
                for (int k = 1; k <= WorldGrid.TextureTiles; k++)
                    WorldGrid.IsAccent(start + k, 1, offset).ShouldBe(k % WorldGrid.AccentInterval == 0);
            }
        }
    }

    [Test]
    public void DefaultTextureRepeats_StartOnMultiplesOfSixteen_AsBefore()
    {
        foreach (int tile in new[] { 0, 1, 15, 16, 17, 4199 })
            WorldGrid.TextureRepeatStart(tile, WorldGrid.DefaultOffset).ShouldBe(tile / 16 * 16);
    }

    // ── Bounds ──

    [Test]
    [Arguments(int.MinValue, 1)]
    [Arguments(0, 1)]
    [Arguments(1, 1)]
    [Arguments(37, 37)]
    [Arguments(256, 256)]
    [Arguments(257, 256)]
    [Arguments(int.MaxValue, 256)]
    public void ClampSpacing_KeepsWholePositiveTileCounts(int value, int expected)
    {
        WorldGrid.ClampSpacing(value).ShouldBe(expected);
    }

    [Test]
    [Arguments(int.MinValue, -255)]
    [Arguments(-256, -255)]
    [Arguments(-3, -3)]
    [Arguments(0, 0)]
    [Arguments(255, 255)]
    [Arguments(int.MaxValue, 255)]
    public void ClampOffset_KeepsSignedTileOffsetsInRange(int value, int expected)
    {
        WorldGrid.ClampOffset(value).ShouldBe(expected);
    }

    private static bool[,] LoadGridAlpha(out int size)
    {
        using var stream = typeof(WorldGrid).Assembly.GetManifestResourceStream("TEdit.Images.Overlays.grid.png");
        stream.ShouldNotBeNull();
        var frame = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        var bgra = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        size = bgra.PixelWidth;
        bgra.PixelHeight.ShouldBe(bgra.PixelWidth);
        var pixels = new byte[size * size * 4];
        bgra.CopyPixels(pixels, size * 4, 0);
        var ink = new bool[size, size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                ink[x, y] = pixels[(y * size + x) * 4 + 3] > 0;
        return ink;
    }
}
