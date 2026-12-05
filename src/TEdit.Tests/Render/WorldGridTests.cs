using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TEdit.Render;
using Xunit;

namespace TEdit.Tests.Render;

public class WorldGridTests
{
    private const int PixelsPerTile = 16;

    // ── The texture the renderer draws from ──

    [Fact]
    public void DefaultGrid_MatchesTextureLinesAndAccents()
    {
        var ink = LoadGridAlpha(out int size);
        Assert.Equal(WorldGrid.TextureTiles * PixelsPerTile, size);

        for (int boundary = 1; boundary <= WorldGrid.TextureTiles; boundary++)
        {
            // grid.png draws boundary b in the last pixel column/row of tile b - 1.
            int px = boundary * PixelsPerTile - 1;
            int column = Enumerable.Range(0, size).Count(y => ink[px, y]);
            int row = Enumerable.Range(0, size).Count(x => ink[x, px]);
            bool accent = WorldGrid.IsAccent(boundary, WorldGrid.DefaultSpacing, WorldGrid.DefaultOffset);

            Assert.True(column > 0, $"no vertical line on boundary {boundary}");
            Assert.True(row > 0, $"no horizontal line on boundary {boundary}");
            Assert.Equal(accent, column == size);
            Assert.Equal(accent, row == size);
        }
    }

    [Fact]
    public void LineStrips_RepeatSeamlesslyPerTile()
    {
        // Custom spacing draws lines from the first 48 px of column/row 15 (dashed) and 63 (solid).
        var ink = LoadGridAlpha(out _);
        const int strip = 3 * PixelsPerTile;
        for (int i = 0; i < strip; i++)
        {
            int inTile = i % PixelsPerTile;
            Assert.Equal(ink[15, inTile], ink[15, i]);
            Assert.Equal(ink[inTile, 15], ink[i, 15]);
            Assert.True(ink[63, i]);
            Assert.True(ink[i, 63]);
        }
        Assert.Contains(false, Enumerable.Range(0, PixelsPerTile).Select(y => ink[15, y]));
    }

    // ── Coordinate math ──

    [Theory]
    [InlineData(0, 1, 0, 0)]
    [InlineData(5, 1, 0, 5)]
    [InlineData(5, 4, 0, 8)]
    [InlineData(8, 4, 0, 8)]
    [InlineData(5, 4, 1, 5)]
    [InlineData(6, 4, 1, 9)]
    [InlineData(0, 10, -3, 7)]
    [InlineData(-5, 4, 0, -4)]
    [InlineData(-5, 3, 2, -4)]
    [InlineData(100, 256, 255, 255)]
    public void FirstLineAtOrAfter_ReturnsNearestAlignedBoundary(int boundary, int spacing, int offset, int expected)
    {
        Assert.Equal(expected, WorldGrid.FirstLineAtOrAfter(boundary, spacing, offset));
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(3, -2)]
    [InlineData(5, 7)]
    [InlineData(16, -15)]
    [InlineData(256, 255)]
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
            Assert.Equal(all.Where(b => b > left && b <= right), shown);
        }
    }

    [Fact]
    public void Accents_AreEveryFourthLineCountedFromTheOffset()
    {
        // spacing 3, offset -2 → lines at ..., -2, 1, 4, 7, 10 ...; accents at -2, 10, 22, ...
        Assert.True(WorldGrid.IsAccent(-2, 3, -2));
        Assert.False(WorldGrid.IsAccent(1, 3, -2));
        Assert.False(WorldGrid.IsAccent(4, 3, -2));
        Assert.False(WorldGrid.IsAccent(7, 3, -2));
        Assert.True(WorldGrid.IsAccent(10, 3, -2));
        Assert.True(WorldGrid.IsAccent(-14, 3, -2));

        // Accents follow the offset, not the world origin.
        Assert.True(WorldGrid.IsAccent(5, 5, 5));
        Assert.False(WorldGrid.IsAccent(5, 5, 0));
    }

    [Fact]
    public void TextureRepeats_StartOnAccentLinesAroundEveryTile()
    {
        for (int offset = WorldGrid.MinOffset; offset <= WorldGrid.MaxOffset; offset += 17)
        {
            for (int tile = 0; tile < 200; tile += 3)
            {
                int start = WorldGrid.TextureRepeatStart(tile, offset);
                Assert.InRange(tile - start, 0, WorldGrid.TextureTiles - 1);
                // The texture's solid lines are at start + 4k; they must be the accent lines of the one-tile grid.
                for (int k = 1; k <= WorldGrid.TextureTiles; k++)
                    Assert.Equal(k % WorldGrid.AccentInterval == 0, WorldGrid.IsAccent(start + k, 1, offset));
            }
        }
    }

    [Fact]
    public void DefaultTextureRepeats_StartOnMultiplesOfSixteen_AsBefore()
    {
        foreach (int tile in new[] { 0, 1, 15, 16, 17, 4199 })
            Assert.Equal(tile / 16 * 16, WorldGrid.TextureRepeatStart(tile, WorldGrid.DefaultOffset));
    }

    // ── Bounds ──

    [Theory]
    [InlineData(int.MinValue, 1)]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(37, 37)]
    [InlineData(256, 256)]
    [InlineData(257, 256)]
    [InlineData(int.MaxValue, 256)]
    public void ClampSpacing_KeepsWholePositiveTileCounts(int value, int expected)
    {
        Assert.Equal(expected, WorldGrid.ClampSpacing(value));
    }

    [Theory]
    [InlineData(int.MinValue, -255)]
    [InlineData(-256, -255)]
    [InlineData(-3, -3)]
    [InlineData(0, 0)]
    [InlineData(255, 255)]
    [InlineData(int.MaxValue, 255)]
    public void ClampOffset_KeepsSignedTileOffsetsInRange(int value, int expected)
    {
        Assert.Equal(expected, WorldGrid.ClampOffset(value));
    }

    private static bool[,] LoadGridAlpha(out int size)
    {
        using var stream = typeof(WorldGrid).Assembly.GetManifestResourceStream("TEdit.Images.Overlays.grid.png");
        Assert.NotNull(stream);
        var frame = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        var bgra = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        size = bgra.PixelWidth;
        Assert.Equal(bgra.PixelWidth, bgra.PixelHeight);
        var pixels = new byte[size * size * 4];
        bgra.CopyPixels(pixels, size * 4, 0);
        var ink = new bool[size, size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                ink[x, y] = pixels[(y * size + x) * 4 + 3] > 0;
        return ink;
    }
}
