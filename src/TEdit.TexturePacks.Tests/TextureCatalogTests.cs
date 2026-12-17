namespace TEdit.TexturePacks.Tests;

public sealed class TextureCatalogTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
    private string Images => _root.CreateSubdirectory("Images").FullName;
    private string Cache => Path.Combine(_root.FullName, "Cache");
    private string FilePath => Path.Combine(Cache, "Vanilla.tcache");

    public void Dispose() => _root.Delete(recursive: true);

    [Test]
    public async Task ReportsOneSummaryPerLoadEvenWhenAssetsAreUnreadable()
    {
        WriteXnb("Tiles_0", 42);
        File.WriteAllBytes(Path.Combine(Images, "Wall_1.xnb"), [1, 2, 3]);
        WriteMod(12);
        File.WriteAllBytes(Path.Combine(_root.FullName, "bad.tmod"), [1, 2, 3]);
        Directory.CreateDirectory(Cache);
        File.WriteAllBytes(FilePath, [1, 2, 3]);
        var summaries = new System.Collections.Concurrent.ConcurrentQueue<TextureLoadSummary>();
        using var catalog = new TextureCatalog(_root.FullName, Cache, [_root.FullName],
            observe: (result, error) => { if (error == null) summaries.Enqueue(result); });
        await Task.WhenAll(catalog.Ready, catalog.ModsReady);
        await Assert.That(summaries.Count).IsEqualTo(2);
        await Assert.That(summaries.Single(s => s.Source == TextureSource.Vanilla))
            .IsEqualTo(new TextureLoadSummary(TextureSource.Vanilla, 1, Rebuilt: 1, Skipped: 1, InvalidCache: true));
        await Assert.That(summaries.Single(s => s.Source == TextureSource.Mods))
            .IsEqualTo(new TextureLoadSummary(TextureSource.Mods, 1, Skipped: 1));

        for (int i = 0; i < 3; i++)
        {
            using var fallback = catalog.Open("Wall_1");
            await Assert.That(fallback).IsNotNull();
        }
        await Assert.That(summaries.Count).IsEqualTo(3);
        await Assert.That(summaries.Single(s => s.Source == TextureSource.Bundle).Count).IsGreaterThan(0);
        await catalog.RefreshAsync();
        await Assert.That(summaries.Last()).IsEqualTo(new TextureLoadSummary(TextureSource.Vanilla, 1, Skipped: 1));
    }

    [Test]
    public async Task MissingBundleIsReportedOnceAndObserverCannotChangeLookup()
    {
        Exception? failure = null;
        int loads = 0;
        using var catalog = new TextureCatalog(null, Cache, null, null, _root.FullName, (result, error) =>
        {
            if (result.Source != TextureSource.Bundle) return;
            failure = error;
            loads++;
            throw new InvalidOperationException();
        });
        await Assert.That(catalog.HasContent).IsFalse();
        await Assert.That(catalog.Open("Tiles_0")).IsNull();
        await Assert.That(loads).IsEqualTo(1);
        await Assert.That(failure is FileNotFoundException).IsTrue();
    }

    [Test]
    public async Task OfflineUsesBundledVanillaOnly()
    {
        using var catalog = new TextureCatalog(null, Cache);
        await Assert.That(catalog.HasContent).IsTrue();
        using var tile = catalog.Open(@"images\tiles_0.XNB");
        await Assert.That(tile).IsNotNull();
        await Assert.That((tile!.Width, tile.Height, tile.ByteCount)).IsEqualTo((288, 270, 288 * 270 * 4));
        await Assert.That(catalog.Open("Tiles_65000")).IsNull();
        await Assert.That(catalog.Open("../Tiles_0")).IsNull();
        await Assert.That(catalog.OpenMod("missing", "Tiles", "Tiles_0")).IsNull();
        await Assert.That(Directory.Exists(Cache)).IsFalse();
    }

    [Test]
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
        await Assert.That(catalog.Generation).IsEqualTo(1);
        await Assert.That(sample!.Width).IsEqualTo(288);
        await Parallel.ForAsync(0, 32, async (_, _) =>
        {
            using var sheet = catalog.Open("Images/Tiles_0");
            await Assert.That(sheet!.Width).IsEqualTo(3);
            await Assert.That(sheet.Bytes.ToArray().SequenceEqual(new byte[] { 42, 1, 2, 255, 0, 0, 0, 0, 0, 0, 0, 0 })).IsTrue();
        });
        catalog.Dispose();
        await Assert.That(catalog.Open("Tiles_0")).IsNull();
        await Assert.That(sample.Pixels.Length >= sample.ByteCount).IsTrue();
        sample.Dispose();
        await Assert.That(() => sample.Pixels).ThrowsExactly<ObjectDisposedException>();
    }

    [Test]
    public async Task RefreshUsesShaForReplacementsAndDetectsAdditionsAndRemovals()
    {
        string path = WriteXnb("Wall_1", 15);
        var stamp = File.GetLastWriteTimeUtc(path);
        using var catalog = new TextureCatalog(_root.FullName, Cache);
        await catalog.Ready;
        await Assert.That(File.Exists(FilePath)).IsTrue();
        using var before = catalog.Open("Wall_1");
        await Assert.That(before!.Pixels[0]).IsEqualTo(15);
        var cacheStamp = File.GetLastWriteTimeUtc(FilePath);
        await catalog.RefreshAsync();
        await Assert.That(File.GetLastWriteTimeUtc(FilePath)).IsEqualTo(cacheStamp);
        WriteXnb("Wall_1", 16);
        File.SetLastWriteTimeUtc(path, stamp);
        WriteXnb("Item_1", 17);
        using var newFile = catalog.Open("Item_1");
        await Assert.That(newFile!.Pixels[0]).IsEqualTo(17);
        await catalog.RefreshAsync();
        using var after = catalog.Open("Wall_1");
        using var added = catalog.Open("Item_1");
        await Assert.That(after!.Pixels[0]).IsEqualTo(16);
        await Assert.That(added!.Pixels[0]).IsEqualTo(17);
        File.Delete(path);
        await catalog.RefreshAsync();
        using var removed = catalog.Open("Wall_1");
        await Assert.That(removed!.Width).IsEqualTo(468);
        await Assert.That(catalog.Generation).IsEqualTo(4);
    }

    [Test]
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
            await Assert.That(new FileInfo(FilePath).Length > 3).IsTrue();
            using var locked = catalog.Open("Wall_1");
            using var bad = catalog.Open("Tiles_0");
            using var item = catalog.Open("Item_1");
            await Assert.That(locked!.Width).IsEqualTo(468);
            await Assert.That(bad!.Width).IsEqualTo(288);
            await Assert.That(item!.Pixels[0]).IsEqualTo(18);
        }
        using var direct = catalog.Open("Wall_1");
        await Assert.That(direct!.Pixels[0]).IsEqualTo(17);
    }

    [Test]
    public async Task UnwritableCacheKeepsFullPixelsInMemory()
    {
        WriteXnb("Tiles_0", 37);
        File.WriteAllText(Cache, "file blocking directory creation");
        using var catalog = new TextureCatalog(_root.FullName, Cache);
        await catalog.Ready;
        using var sheet = catalog.Open("Tiles_0");
        await Assert.That(sheet!.Pixels[0]).IsEqualTo(37);
        await Assert.That(File.Exists(FilePath)).IsFalse();
    }

    [Test]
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
            await Assert.That(catalog.ModGeneration).IsEqualTo(1);
            using var mod = catalog.OpenMod("Test", "Tiles", "Tiles_0");
            using var vanilla = catalog.Open("Tiles_0");
            await Assert.That(mod!.Pixels[0]).IsEqualTo(value);
            await Assert.That(vanilla!.Width).IsEqualTo(288);
            await Assert.That(catalog.OpenMod("Test", "Walls", "Tiles_0")).IsNull();
            await Assert.That(catalog.OpenMod("Test", "Items", "Tiles_0")).IsNull();
            await Assert.That(catalog.OpenMod("Other", "Tiles", "Tiles_0")).IsNull();
            await Assert.That(Directory.GetFiles(Path.Combine(Cache, "Mods"))).HasSingleItem();
            await Assert.That(File.Exists(FilePath)).IsFalse();
            if (value == 99)
            {
                File.Delete(file);
                await catalog.RefreshModsAsync();
                await Assert.That(catalog.ModGeneration).IsEqualTo(2);
                await Assert.That(catalog.OpenMod("Test", "Tiles", "Tiles_0")).IsNull();
            }
        }
    }

    [Test]
    public async Task DisposingDuringStartupIsSafe()
    {
        WriteXnb("Tiles_0", 8);
        WriteMod(4);
        var catalog = new TextureCatalog(_root.FullName, Cache, [_root.FullName]);
        catalog.Dispose();
        await Task.WhenAll(catalog.Ready, catalog.ModsReady);
        await Assert.That(catalog.HasContent).IsFalse();
        await Assert.That(catalog.Open("Tiles_0")).IsNull();
        await Assert.That(catalog.OpenMod("Test", "Tiles", "Tiles_0")).IsNull();
        await Assert.That(Directory.GetFiles(_root.FullName, "*.tmp", SearchOption.AllDirectories)).IsEmpty();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task MissingOrCorruptBundleUsesXnbEvenBeforeReady(bool corrupt)
    {
        if (corrupt) File.WriteAllBytes(Path.Combine(_root.FullName, TexturePack.FileName), [1, 2, 3]);
        using var offline = new TextureCatalog(null, Cache, null, null, _root.FullName);
        await Assert.That(offline.HasContent).IsFalse();
        await Assert.That(offline.Open("Tiles_0")).IsNull();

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
            await Assert.That(catalog.Ready.IsCompleted).IsFalse();
            using var direct = catalog.Open("Tiles_0");
            await Assert.That(direct!.Pixels[0]).IsEqualTo(45);
            await Assert.That(catalog.Open("Wall_1")).IsNull();
        }
        finally { gate.Set(); }
        await catalog.Ready;
        using var cached = catalog.Open("Tiles_0");
        await Assert.That(cached!.Pixels[0]).IsEqualTo(45);
    }

    [Test]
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
            await Assert.That(fallback!.Width).IsEqualTo(468);
            await Assert.That(changed!.Pixels[0]).IsEqualTo(13);
        }

        var lastComplete = File.ReadAllBytes(FilePath);
        await Assert.That(() => TextureCacheFile.Write(FilePath, 0, writer =>
        {
            writer.Write(123);
            throw new IOException("Interrupted cache write");
        })).ThrowsExactly<IOException>();
        await Assert.That(File.ReadAllBytes(FilePath).SequenceEqual(lastComplete)).IsTrue();
        await Assert.That(Directory.GetFiles(Cache, "*.tmp")).IsEmpty();
        File.WriteAllBytes(FilePath + ".orphan.tmp", [1, 2, 3]);
        File.Delete(item);
        using var next = new TextureCatalog(_root.FullName, Cache);
        await next.Ready;
        using var restored = next.Open("Wall_1");
        using var removed = next.Open("Item_1");
        await Assert.That(restored!.Pixels[0]).IsEqualTo(11);
        await Assert.That(removed!.Width).IsEqualTo(32);
    }

    [Test]
    public async Task DamagedModCacheRecoversOnlyFromInstalledArchive()
    {
        var archive = WriteMod(91);
        using var catalog = new TextureCatalog(null, Cache, [_root.FullName]);
        await catalog.ModsReady;
        string file = Directory.GetFiles(Path.Combine(Cache, "Mods")).Single();
        byte[] bytes = File.ReadAllBytes(file);
        bytes[^1] ^= 1;
        File.WriteAllBytes(file, bytes);
        await catalog.RefreshModsAsync();
        using var repaired = catalog.OpenMod("Test", "Tiles", "Tiles_0");
        await Assert.That(repaired!.Pixels[0]).IsEqualTo(91);
        await Assert.That(File.ReadAllBytes(file)[^1]).IsNotEqualTo(bytes[^1]);
        File.WriteAllText(archive, "invalid");
        await catalog.RefreshModsAsync();
        await Assert.That(catalog.OpenMod("Test", "Tiles", "Tiles_0")).IsNull();
    }

    [Test]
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
        await Assert.That(newer!.Pixels[0]).IsEqualTo(12);
        File.Copy(WriteMod(15), Path.Combine(local.FullName, "Test.tmod"));
        await catalog.RefreshModsAsync();
        using var preferred = catalog.OpenMod("Test", "Tiles", "Tiles_0");
        await Assert.That(preferred!.Pixels[0]).IsEqualTo(15);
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

    [Test]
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
            await Assert.That(sheet!.Pixels[0]).IsEqualTo(expected);
        }
        await Assert.That(catalog.OpenMod("Test", "Tiles", "Stone")).IsNull();
        await Assert.That(catalog.OpenMod("Test", "Tiles", "Unused")).IsNull();
        await Assert.That(catalog.OpenMod("Test", "Items", "CoralTile")).IsNull();
    }

    [Test]
    public async Task NonstandardPathsWorkOnlyForMissingCategories()
    {
        WriteArchive(("Components/UnitTile", 42), ("Items/Icon", 18), ("Stations/Stone", 33));
        using var catalog = new TextureCatalog(null, Cache, [_root.FullName]);
        await catalog.ModsReady;
        using var tile = catalog.OpenMod("Test", "Tiles", "Unit");
        using var wall = catalog.OpenMod("Test", "Walls", "SafeStone");
        await Assert.That(tile!.Pixels[0]).IsEqualTo(42);
        await Assert.That(wall!.Pixels[0]).IsEqualTo(33);
        await Assert.That(catalog.OpenMod("Test", "Tiles", "Icon")).IsNull();
        await Assert.That(catalog.OpenMod("Test", "Items", "UnitTile")).IsNull();
        await Assert.That(catalog.OpenMod("Test", "Flat", "Stone")).IsNull();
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
