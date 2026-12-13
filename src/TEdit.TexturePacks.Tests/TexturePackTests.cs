using System.IO;
using Xunit;

namespace TEdit.TexturePacks.Tests;

public class TexturePackTests
{
    private static string PackPath(string name) => Path.Combine(AppContext.BaseDirectory, "Content", name);
    private static TexturePack Open(string name) => new(File.ReadAllBytes(PackPath(name)));

    [Theory]
    [InlineData(@"Images\Tiles_0", 288, 270)]
    [InlineData("images/wall_1", 468, 180)]
    [InlineData("Images/Item_1", 32, 32)]
    [InlineData("Images/TownNPCs/Guide_Default", 40, 1456)]
    [InlineData("Images/Armor_Legs_100", 40, 1120)]
    [InlineData("Images/Background_55", 1024, 533)]
    public void RestoresNativeDimensionsAndAlpha(string key, int width, int height)
    {
        var half = Open(TexturePack.FileName);
        Assert.True(half.TryRead(key, out int w, out int h, out var pixels));
        Assert.Equal((width, height, width * height), (w, h, pixels.Length));
        Assert.Contains(pixels, p => p.A > 0);
#if DEBUG
        foreach (string file in new[] { "Vanilla.full.tpack", "Vanilla.quarter.tpack" })
        {
            if (!File.Exists(PackPath(file))) continue;
            Assert.True(Open(file).TryRead(key, out int otherW, out int otherH, out var other));
            Assert.Equal((width, height), (otherW, otherH));
            Assert.True(pixels.Select(p => p.A).SequenceEqual(other.Select(p => p.A)));
        }
#endif
    }

    [Theory]
    [InlineData("Images/Item_1", 11)]
    [InlineData("Images/Tiles_105", 72)]
    [InlineData("Images/Tiles_4", 256)]
    [InlineData("Images/Tiles_21", 587)]
    [InlineData("Images/Tiles_242", 6367)]
    public void HalfSamplingPreservesSpriteVariantColors(string key, int expectedColors)
    {
        Assert.True(Open(TexturePack.FileName).TryRead(key, out _, out _, out var half));
        Assert.Equal(expectedColors, half.Where(p => p.A == 255).Distinct().Count());
#if DEBUG
        if (File.Exists(PackPath("Vanilla.full.tpack")))
        {
            Assert.True(Open("Vanilla.full.tpack").TryRead(key, out _, out _, out var full));
            Assert.True(half.AsSpan().SequenceEqual(full));
        }
#endif
    }

    [Theory]
    [InlineData(0, 3)]
    [InlineData(15, 3)]
    [InlineData(16, 5)]
    [InlineData(255, 5)]
    [InlineData(256, 10)]
    public void IndexSizeIncludesTransparencyAndPartialBytes(int colors, int expectedBytes) =>
        Assert.Equal(expectedBytes, TexturePack.IndexBytes(5, colors));

    [Fact]
    public void OnlyExactVanillaPathsAreEligible()
    {
        var pack = Open(TexturePack.FileName);
        foreach (string name in new[] { "Mod/Images/Tiles_0", "Images/Tiles_65535", "Images/Gore_1", "Images/Projectile_1" })
            Assert.False(pack.TryRead(name, out _, out _, out _));
    }

    [Fact]
    public void RejectsBrokenIndex()
    {
        var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Content", TexturePack.FileName));
        Assert.Throws<InvalidDataException>(() => new TexturePack(bytes[..12]));
        bytes[0] ^= 1;
        Assert.Throws<InvalidDataException>(() => new TexturePack(bytes));
    }
}
