using System.IO;

namespace TEdit.TexturePacks.Tests;

public class TexturePackTests
{
    private static string PackPath(string name) => Path.Combine(AppContext.BaseDirectory, "Content", name);
    private static TexturePack Open(string name) => new(File.ReadAllBytes(PackPath(name)));

    [Test]
    [Arguments(@"Images\Tiles_0", 288, 270)]
    [Arguments("images/wall_1", 468, 180)]
    [Arguments("Images/Item_1", 32, 32)]
    [Arguments("Images/TownNPCs/Guide_Default", 40, 1456)]
    [Arguments("Images/Armor_Legs_100", 40, 1120)]
    [Arguments("Images/Background_55", 1024, 533)]
    public async Task RestoresNativeDimensionsAndAlpha(string key, int width, int height)
    {
        var half = Open(TexturePack.FileName);
        await Assert.That(half.TryRead(key, out int w, out int h, out var pixels)).IsTrue();
        await Assert.That((w, h, pixels.Length)).IsEqualTo((width, height, width * height));
        await Assert.That(pixels.Any(p => p.A > 0)).IsTrue();
#if DEBUG
        foreach (string file in new[] { "Vanilla.full.tpack", "Vanilla.quarter.tpack" })
        {
            if (!File.Exists(PackPath(file))) continue;
            await Assert.That(Open(file).TryRead(key, out int otherW, out int otherH, out var other)).IsTrue();
            await Assert.That((otherW, otherH)).IsEqualTo((width, height));
            await Assert.That(pixels.Select(p => p.A).SequenceEqual(other.Select(p => p.A))).IsTrue();
        }
#endif
    }

    [Test]
    [Arguments("Images/Item_1", 11)]
    [Arguments("Images/Tiles_105", 72)]
    [Arguments("Images/Tiles_4", 256)]
    [Arguments("Images/Tiles_21", 587)]
    [Arguments("Images/Tiles_242", 6367)]
    public async Task HalfSamplingPreservesSpriteVariantColors(string key, int expectedColors)
    {
        await Assert.That(Open(TexturePack.FileName).TryRead(key, out _, out _, out var half)).IsTrue();
        await Assert.That(half.Where(p => p.A == 255).Distinct().Count()).IsEqualTo(expectedColors);
#if DEBUG
        if (File.Exists(PackPath("Vanilla.full.tpack")))
        {
            await Assert.That(Open("Vanilla.full.tpack").TryRead(key, out _, out _, out var full)).IsTrue();
            await Assert.That(half.AsSpan().SequenceEqual(full)).IsTrue();
        }
#endif
    }

    [Test]
    [Arguments(0, 3)]
    [Arguments(15, 3)]
    [Arguments(16, 5)]
    [Arguments(255, 5)]
    [Arguments(256, 10)]
    public async Task IndexSizeIncludesTransparencyAndPartialBytes(int colors, int expectedBytes) =>
        await Assert.That(TexturePack.IndexBytes(5, colors)).IsEqualTo(expectedBytes);

    [Test]
    public async Task OnlyExactVanillaPathsAreEligible()
    {
        var pack = Open(TexturePack.FileName);
        foreach (string name in new[] { "Mod/Images/Tiles_0", "Images/Tiles_65535", "Images/Gore_1", "Images/Projectile_1" })
            await Assert.That(pack.TryRead(name, out _, out _, out _)).IsFalse();
    }

    [Test]
    public async Task RejectsBrokenIndex()
    {
        var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Content", TexturePack.FileName));
        await Assert.That(() => new TexturePack(bytes[..12])).ThrowsExactly<InvalidDataException>();
        bytes[0] ^= 1;
        await Assert.That(() => new TexturePack(bytes)).ThrowsExactly<InvalidDataException>();
    }
}
