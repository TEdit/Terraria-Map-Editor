using Xunit;

namespace TEdit.TexturePacks.Tests;

public sealed class TextureCatalogTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
    private string Images => _root.CreateSubdirectory("Images").FullName;
    private string Cache => Path.Combine(_root.FullName, "Cache");
    private string FilePath => Path.Combine(Cache, "Vanilla.tcache");

    public void Dispose() => _root.Delete(recursive: true);

    [Fact]
    public void OfflineUsesBundledVanillaOnly()
    {
        using var catalog = new TextureCatalog(null, Cache);
        Assert.True(catalog.HasContent);
        using var tile = catalog.Open(@"images\tiles_0.XNB");
        Assert.NotNull(tile);
        Assert.Equal((288, 270, 288 * 270 * 4), (tile.Width, tile.Height, tile.ByteCount));
        Assert.Null(catalog.Open("Tiles_65000"));
        Assert.Null(catalog.Open("../Tiles_0"));
        Assert.Null(catalog.OpenMod("missing", "Tiles", "Tiles_0"));
        Assert.False(Directory.Exists(Cache));
    }

    [Fact]
    public async Task HalfDuringBuildThenUsesOriginalAndRetainsOutstandingLeases()
    {
        WriteXnb("TIles_0", 42);
        using var gate = new ManualResetEventSlim(false);
        var blocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var catalog = new TextureCatalog(_root.FullName, Cache, log: message =>
        {
            if (!message.StartsWith("Full texture pack ready")) return;
            blocked.TrySetResult();
            gate.Wait(TimeSpan.FromSeconds(10));
        });
        await blocked.Task.WaitAsync(TimeSpan.FromSeconds(10));
        using var sample = catalog.Open("Tiles_0");
        gate.Set();
        await catalog.Ready;
        Assert.Equal(1, catalog.Generation);
        Assert.Equal(288, sample!.Width);
        Parallel.For(0, 32, _ =>
        {
            using var sheet = catalog.Open("Images/Tiles_0");
            Assert.Equal(3, sheet!.Width);
            Assert.Equal(new byte[] { 42, 1, 2, 255, 0, 0, 0, 0, 0, 0, 0, 0 }, sheet.Bytes.ToArray());
        });
        catalog.Dispose();
        Assert.Null(catalog.Open("Tiles_0"));
        Assert.True(sample.Pixels.Length >= sample.ByteCount);
        sample.Dispose();
        Assert.Throws<ObjectDisposedException>(() => sample.Pixels);
    }

    [Fact]
    public async Task RefreshUsesShaForReplacementsAndDetectsAdditionsAndRemovals()
    {
        string path = WriteXnb("Wall_1", 15);
        var stamp = File.GetLastWriteTimeUtc(path);
        using var catalog = new TextureCatalog(_root.FullName, Cache);
        await catalog.Ready;
        Assert.True(File.Exists(FilePath));
        using var before = catalog.Open("Wall_1");
        Assert.Equal(15, before!.Pixels[0]);
        var cacheStamp = File.GetLastWriteTimeUtc(FilePath);
        await catalog.RefreshAsync();
        Assert.Equal(cacheStamp, File.GetLastWriteTimeUtc(FilePath));
        WriteXnb("Wall_1", 16);
        File.SetLastWriteTimeUtc(path, stamp);
        WriteXnb("Item_1", 17);
        using var newFile = catalog.Open("Item_1");
        Assert.Equal(17, newFile!.Pixels[0]);
        await catalog.RefreshAsync();
        using var after = catalog.Open("Wall_1");
        using var added = catalog.Open("Item_1");
        Assert.Equal(16, after!.Pixels[0]);
        Assert.Equal(17, added!.Pixels[0]);
        File.Delete(path);
        await catalog.RefreshAsync();
        using var removed = catalog.Open("Wall_1");
        Assert.Equal(468, removed!.Width);
        Assert.Equal(4, catalog.Generation);
    }

    [Fact]
    public async Task CorruptionLockedAndPartialSourcesAreIsolatedPerSheet()
    {
        string path = WriteXnb("Wall_1", 17);
        WriteXnb("Item_1", 18);
        using var catalog = new TextureCatalog(_root.FullName, Cache);
        await catalog.Ready;
        File.WriteAllBytes(FilePath, [1, 2, 3]);
        File.WriteAllText(Path.Combine(Images, "Tiles_0.xnb"), "bad");
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await catalog.RefreshAsync();
            Assert.True(new FileInfo(FilePath).Length > 3);
            using var locked = catalog.Open("Wall_1");
            using var bad = catalog.Open("Tiles_0");
            using var item = catalog.Open("Item_1");
            Assert.Equal(468, locked!.Width);
            Assert.Equal(288, bad!.Width);
            Assert.Equal(18, item!.Pixels[0]);
        }
        using var direct = catalog.Open("Wall_1");
        Assert.Equal(17, direct!.Pixels[0]);
    }

    [Fact]
    public async Task UnwritableCacheKeepsFullPixelsInMemory()
    {
        WriteXnb("Tiles_0", 37);
        File.WriteAllText(Cache, "file blocking directory creation");
        using var catalog = new TextureCatalog(_root.FullName, Cache);
        await catalog.Ready;
        using var sheet = catalog.Open("Tiles_0");
        Assert.Equal(37, sheet!.Pixels[0]);
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public async Task ModPackRequiresInstalledSourceAndRebuildsOnArchiveDigestChange()
    {
        string file = WriteMod(64);
        var stamp = File.GetLastWriteTimeUtc(file);
        foreach (byte value in new byte[] { 64, 64, 99 })
        {
            if (value == 99)
            {
                WriteMod(value);
                File.SetLastWriteTimeUtc(file, stamp);
            }
            using var catalog = new TextureCatalog(null, Cache, [_root.FullName]);
            await catalog.ModsReady;
            Assert.Equal(1, catalog.ModGeneration);
            using var mod = catalog.OpenMod("Test", "Tiles", "Tiles_0");
            using var vanilla = catalog.Open("Tiles_0");
            Assert.Equal(value, mod!.Pixels[0]);
            Assert.Equal(288, vanilla!.Width);
            Assert.Null(catalog.OpenMod("Test", "Walls", "Tiles_0"));
            Assert.Null(catalog.OpenMod("Test", "Items", "Tiles_0"));
            Assert.Null(catalog.OpenMod("Other", "Tiles", "Tiles_0"));
            Assert.Single(Directory.GetFiles(Path.Combine(Cache, "Mods")));
            Assert.False(File.Exists(FilePath));
            if (value == 99)
            {
                File.Delete(file);
                await catalog.RefreshModsAsync();
                Assert.Equal(2, catalog.ModGeneration);
                Assert.Null(catalog.OpenMod("Test", "Tiles", "Tiles_0"));
            }
        }
    }

    [Fact]
    public async Task DisposingDuringStartupIsSafe()
    {
        WriteXnb("Tiles_0", 8);
        WriteMod(4);
        var catalog = new TextureCatalog(_root.FullName, Cache, [_root.FullName]);
        catalog.Dispose();
        await Task.WhenAll(catalog.Ready, catalog.ModsReady);
        Assert.False(catalog.HasContent);
        Assert.Null(catalog.Open("Tiles_0"));
        Assert.Null(catalog.OpenMod("Test", "Tiles", "Tiles_0"));
        Assert.Empty(Directory.GetFiles(_root.FullName, "*.tmp", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MissingOrCorruptBundleUsesXnbEvenBeforeReady(bool corrupt)
    {
        if (corrupt) File.WriteAllBytes(Path.Combine(_root.FullName, TexturePack.FileName), [1, 2, 3]);
        using var offline = new TextureCatalog(null, Cache, null, null, _root.FullName);
        Assert.False(offline.HasContent);
        Assert.Null(offline.Open("Tiles_0"));

        WriteXnb("Tiles_0", 45);
        using var gate = new ManualResetEventSlim(false);
        var blocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var catalog = new TextureCatalog(_root.FullName, Cache, null, message =>
        {
            if (!message.StartsWith("Full texture pack ready")) return;
            blocked.TrySetResult();
            gate.Wait(TimeSpan.FromSeconds(10));
        }, _root.FullName);
        await blocked.Task.WaitAsync(TimeSpan.FromSeconds(10));
        try
        {
            Assert.False(catalog.Ready.IsCompleted);
            using var direct = catalog.Open("Tiles_0");
            Assert.Equal(45, direct!.Pixels[0]);
            Assert.Null(catalog.Open("Wall_1"));
        }
        finally { gate.Set(); }
        await catalog.Ready;
        using var cached = catalog.Open("Tiles_0");
        Assert.Equal(45, cached!.Pixels[0]);
    }

    [Fact]
    public async Task RestartAfterPartialRefreshRecoversRestoredFileAndRejectsRemovedFile()
    {
        string wall = WriteXnb("Wall_1", 11);
        string item = WriteXnb("Item_1", 12);
        using (var first = new TextureCatalog(_root.FullName, Cache))
        {
            await first.Ready;
            using var locked = File.Open(wall, FileMode.Open, FileAccess.Read, FileShare.None);
            WriteXnb("Item_1", 13);
            await first.RefreshAsync();
            using var fallback = first.Open("Wall_1");
            using var changed = first.Open("Item_1");
            Assert.Equal(468, fallback!.Width);
            Assert.Equal(13, changed!.Pixels[0]);
        }

        var lastComplete = File.ReadAllBytes(FilePath);
        Assert.Throws<IOException>(() => TextureCacheFile.Write(FilePath, 0, writer =>
        {
            writer.Write(123);
            throw new IOException("Interrupted cache write");
        }));
        Assert.Equal(lastComplete, File.ReadAllBytes(FilePath));
        Assert.Empty(Directory.GetFiles(Cache, "*.tmp"));
        File.WriteAllBytes(FilePath + ".orphan.tmp", [1, 2, 3]);
        File.Delete(item);
        using var next = new TextureCatalog(_root.FullName, Cache);
        await next.Ready;
        using var restored = next.Open("Wall_1");
        using var removed = next.Open("Item_1");
        Assert.Equal(11, restored!.Pixels[0]);
        Assert.Equal(32, removed!.Width);
    }

    [Fact]
    public async Task DamagedModCacheRecoversOnlyFromInstalledArchive()
    {
        var archive = WriteMod(91);
        using var catalog = new TextureCatalog(null, Cache, [_root.FullName]);
        await catalog.ModsReady;
        string file = Assert.Single(Directory.GetFiles(Path.Combine(Cache, "Mods")));
        byte[] bytes = File.ReadAllBytes(file);
        bytes[^1] ^= 1;
        File.WriteAllBytes(file, bytes);
        await catalog.RefreshModsAsync();
        using var repaired = catalog.OpenMod("Test", "Tiles", "Tiles_0");
        Assert.Equal(91, repaired!.Pixels[0]);
        Assert.NotEqual(bytes[^1], File.ReadAllBytes(file)[^1]);
        File.WriteAllText(archive, "invalid");
        await catalog.RefreshModsAsync();
        Assert.Null(catalog.OpenMod("Test", "Tiles", "Tiles_0"));
    }

    [Fact]
    public async Task WorkshopVersionsAndRootPriorityChooseOneInstalledArchive()
    {
        var workshop = _root.CreateSubdirectory("Workshop");
        var local = _root.CreateSubdirectory("Local");
        foreach (var (version, value) in new[] { ("2025.9", 9), ("2025.12", 12) })
        {
            var folder = workshop.CreateSubdirectory(Path.Combine("123", version));
            File.Copy(WriteMod((byte)value), Path.Combine(folder.FullName, "Test.tmod"));
        }
        using var catalog = new TextureCatalog(null, Cache, [local.FullName, workshop.FullName]);
        await catalog.ModsReady;
        using var newer = catalog.OpenMod("Test", "Tiles", "Tiles_0");
        Assert.Equal(12, newer!.Pixels[0]);
        File.Copy(WriteMod(15), Path.Combine(local.FullName, "Test.tmod"));
        await catalog.RefreshModsAsync();
        using var preferred = catalog.OpenMod("Test", "Tiles", "Tiles_0");
        Assert.Equal(15, preferred!.Pixels[0]);
    }

    private string WriteXnb(string key, byte red)
    {
        string path = Path.Combine(Images, key + ".xnb");
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write("XNBw"u8);
        writer.Write((byte)5);
        writer.Write((byte)0);
        writer.Write(0);
        writer.Write7BitEncodedInt(1);
        writer.Write("Microsoft.Xna.Framework.Content.Texture2DReader, Microsoft.Xna.Framework.Graphics");
        writer.Write(0);
        writer.Write7BitEncodedInt(0);
        writer.Write7BitEncodedInt(1);
        writer.Write(0);
        writer.Write(3);
        writer.Write(1);
        writer.Write(1);
        writer.Write(12);
        writer.Write(new byte[] { red, 1, 2, 255, 255, 0, 255, 255, 247, 119, 249, 255 });
        writer.BaseStream.Position = 6;
        writer.Write((int)writer.BaseStream.Length);
        return path;
    }

    [Fact]
    public async Task ModNamesPreferExactThenUseCategorySpecificAliases()
    {
        WriteArchive(("Tiles/Coral", 1), ("Tiles/CoralTile", 2), ("Tiles/SandBlock", 3),
            ("Tiles/PlayerLabTurret", 4), ("Tiles/Mud", 5), ("Walls/Stone", 6),
            ("Walls/SafeStone", 7), ("Items/Coral", 8), ("Other/Unused", 9));
        using var catalog = new TextureCatalog(null, Cache, [_root.FullName]);
        await catalog.ModsReady;
        foreach (var (category, name, expected) in new[]
        {
            ("Tiles", "Coral", 1), ("Tiles", "CoralTile", 2), ("Tiles", "Sand", 3),
            ("Tiles", "HostileLabTurret", 4), ("Tiles", "DraedonLabTurret", 4),
            ("Tiles", "MudTile", 5), ("Tiles", "MudBlock", 5),
            ("Walls", "UnsafeStone", 6), ("Walls", "SafeStone", 7), ("Items", "Coral", 8)
        })
        {
            using var sheet = catalog.OpenMod("Test", category, name);
            Assert.Equal(expected, sheet!.Pixels[0]);
        }
        Assert.Null(catalog.OpenMod("Test", "Tiles", "Stone"));
        Assert.Null(catalog.OpenMod("Test", "Tiles", "Unused"));
        Assert.Null(catalog.OpenMod("Test", "Items", "CoralTile"));
    }

    [Fact]
    public async Task NonstandardPathsWorkOnlyForMissingCategories()
    {
        WriteArchive(("Components/UnitTile", 42), ("Items/Icon", 18), ("Stations/Stone", 33));
        using var catalog = new TextureCatalog(null, Cache, [_root.FullName]);
        await catalog.ModsReady;
        using var tile = catalog.OpenMod("Test", "Tiles", "Unit");
        using var wall = catalog.OpenMod("Test", "Walls", "SafeStone");
        Assert.Equal(42, tile!.Pixels[0]);
        Assert.Equal(33, wall!.Pixels[0]);
        Assert.Null(catalog.OpenMod("Test", "Tiles", "Icon"));
        Assert.Null(catalog.OpenMod("Test", "Items", "UnitTile"));
        Assert.Null(catalog.OpenMod("Test", "Flat", "Stone"));
    }

    private string WriteMod(byte red) => WriteArchive(("Tiles/Tiles_0", red));

    private string WriteArchive(params (string Name, byte Red)[] textures)
    {
        string path = Path.Combine(_root.FullName, "2026.6Test.tmod");
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write("TMOD"u8);
        writer.Write("2026.6");
        writer.Write(new byte[276]);
        writer.Write(0);
        writer.Write("Test");
        writer.Write("1.0");
        writer.Write(textures.Length);
        foreach (var texture in textures)
        {
            writer.Write(texture.Name + ".rawimg");
            writer.Write(16);
            writer.Write(16);
        }
        foreach (var texture in textures)
        {
            writer.Write(1);
            writer.Write(1);
            writer.Write(1);
            writer.Write(new byte[] { texture.Red, 1, 2, 255 });
        }
        return path;
    }
}
