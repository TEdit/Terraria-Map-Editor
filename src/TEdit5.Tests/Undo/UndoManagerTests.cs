using System.Globalization;
using TEdit.Editor.Undo;
using TEdit.Terraria;

namespace TEdit5.Tests.Undo;

public sealed class UndoManagerTests
{
    [Test]
    public async Task UndoPublishesOnlyTheReplacementBuffer()
    {
        var world = CreateWorld();
        using var undo = new UndoManager(world, new TemporaryUndoStorage(), null, () => { });
        undo.SaveTile(1, 1);
        world.Tiles[1, 1].Wall = 1;
        await undo.SaveUndoAsync("Pencil");
        var buffers = new List<UndoBuffer?>();
        undo.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(undo.Buffer)) buffers.Add(undo.Buffer);
        };

        undo.Undo();

        buffers.ShouldHaveSingleItem().ShouldBeSameAs(undo.Buffer);
        undo.Buffer.ShouldNotBeNull();
    }

    [Test]
    public void ClearingHistoryNotifiesWhenTheActiveBufferIsReleased()
    {
        using var undo = new UndoManager(CreateWorld(), new TemporaryUndoStorage(), null, () => { });
        var changes = 0;
        var path = undo.GetUndoFileName();
        bool? fileExistsAtRelease = null;
        undo.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName != nameof(undo.Buffer)) return;
            changes++;
            if (undo.Buffer == null) fileExistsAtRelease = File.Exists(path);
        };

        undo.ClearHistory();
        undo.Buffer.ShouldBeNull();
        fileExistsAtRelease.ShouldBe(false);
        changes.ShouldBe(1);

        undo.SaveTile(1, 1);
        undo.Buffer.ShouldNotBeNull();
        changes.ShouldBe(2);
    }

    private static World CreateWorld() => new(100, 100, nameof(UndoManagerTests), 42)
    {
        Version = WorldConfiguration.CompatibleVersion,
        Tiles = new Tile[100, 100]
    };

    private sealed class FailingStorage : IUndoStorage
    {
        public string CacheDirectory { get; } = Directory.CreateTempSubdirectory().FullName;
        public bool Unavailable { get; set; }
        public string UndoPath(int index) =>
            Path.Combine(CacheDirectory, Unavailable ? "missing" : "", $"undo_temp_{index}");
        public int Disposals { get; private set; }
        public TEdit.Utility.CacheCleanupResult Clear() => throw new IOException();
        public void ReportError(Exception error) => throw error;
        public void Dispose()
        {
            Disposals++;
            Directory.Delete(CacheDirectory, true);
        }
    }

    [Test]
    public async Task FailedReplacementReleasesTheDisposedBufferOnce()
    {
        var storage = new FailingStorage();
        var world = CreateWorld();
        using var undo = new UndoManager(world, storage, null, () => { });
        undo.SaveTile(1, 1);
        world.Tiles[1, 1].Wall = 1;
        await undo.SaveUndoAsync("Pencil");
        var buffers = new List<UndoBuffer?>();
        undo.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(undo.Buffer)) buffers.Add(undo.Buffer);
        };

        storage.Unavailable = true;
        Should.Throw<DirectoryNotFoundException>(() => undo.Undo());
        buffers.ShouldHaveSingleItem().ShouldBeNull();
        undo.Buffer.ShouldBeNull();
    }

    [Test]
    public void FailedClearStillDisposesStorageExactlyOnce()
    {
        var storage = new FailingStorage();
        var world = CreateWorld();
        using (var undo = new UndoManager(world, storage, null, () => { }))
        {
            undo.SaveTile(1, 1);
            world.Tiles[1, 1].Wall = 1;
            undo.SaveUndo();
            Should.Throw<IOException>(() => undo.ClearHistory());
            undo.History.ShouldBeEmpty();
            undo.SaveTile(1, 1);
            world.Tiles[1, 1].Wall = 2;
            undo.SaveUndo();
            undo.Undo();
            world.Tiles[1, 1].Wall.ShouldBe((ushort)1);
            undo.Dispose();
        }
        storage.Disposals.ShouldBe(1);
        Directory.Exists(storage.CacheDirectory).ShouldBeFalse();
    }

    [Test]
    public async Task UndoAndRedoRetainOperationNamesAndMoveCurrentPosition()
    {
        var world = CreateWorld();
        var elapsed = TimeSpan.FromMilliseconds(100);
        using var undo = new UndoManager(world, new TemporaryUndoStorage(), null, () => { }, () => elapsed);

        await Commit("Pencil", 1);
        elapsed = TimeSpan.FromMilliseconds(1200);
        await Commit("Brush", 2);

        undo.CurrentIndex.ShouldBe(2);
        undo.RedoCount.ShouldBe(0);
        undo.History.Select(entry => entry.Label).ShouldBe(new[] { "Pencil", "Brush" });
        var first = undo.History[0];
        var second = undo.History[1];
        UndoHistoryEntry.FormatElapsed(first.Elapsed, CultureInfo.InvariantCulture).ShouldBe("100ms");
        UndoHistoryEntry.FormatElapsed(second.Elapsed, CultureInfo.InvariantCulture).ShouldBe("1.2s");
        first.State.ShouldBe(UndoHistoryState.Applied);
        second.State.ShouldBe(UndoHistoryState.Current);

        undo.Undo().ShouldHaveSingleItem();
        first.State.ShouldBe(UndoHistoryState.Current);
        second.State.ShouldBe(UndoHistoryState.Undone);
        undo.Undo().ShouldHaveSingleItem();
        undo.CurrentIndex.ShouldBe(0);
        undo.RedoCount.ShouldBe(2);
        foreach (var row in undo.History) row.State.ShouldBe(UndoHistoryState.Undone);

        undo.Redo().ShouldHaveSingleItem();
        undo.Redo().ShouldHaveSingleItem();
        undo.Redo().ShouldBeEmpty();
        undo.CurrentIndex.ShouldBe(2);
        undo.RedoCount.ShouldBe(0);
        undo.History[0].ShouldBeSameAs(first);
        undo.History[1].ShouldBeSameAs(second);
        first.Elapsed.ShouldBe(TimeSpan.FromMilliseconds(100));
        second.Elapsed.ShouldBe(TimeSpan.FromMilliseconds(1200));
        second.State.ShouldBe(UndoHistoryState.Current);

        async Task Commit(string label, int x)
        {
            undo.SaveTile(x, 1);
            world.Tiles[x, 1].Wall = 1;
            await undo.SaveUndoAsync(label);
        }
    }

    [Test]
    public async Task RapidCommitsCanBeReplayedWithoutWaitingBetweenEdits()
    {
        const int strokeCount = 64;
        var world = CreateWorld();
        using var undo = new UndoManager(world, new TemporaryUndoStorage(), null, () => { });

        for (int stroke = 1; stroke <= strokeCount; stroke++)
        {
            undo.SaveTile(1, 1);
            world.Tiles[1, 1].Wall = (ushort)stroke;
            undo.SaveUndo("Pencil");
        }

        undo.CurrentIndex.ShouldBe(strokeCount);
        for (int stroke = strokeCount; stroke > 0; stroke--)
        {
            (await undo.UndoAsync(world)).ShouldHaveSingleItem();
            ((int)world.Tiles[1, 1].Wall).ShouldBe(stroke - 1);
        }

        for (int stroke = 1; stroke <= strokeCount; stroke++)
        {
            (await undo.RedoAsync(world)).ShouldHaveSingleItem();
            ((int)world.Tiles[1, 1].Wall).ShouldBe(stroke);
        }
    }

    [Test]
    public async Task EmptyCommitKeepsRedoBranchAndNewEditReplacesIt()
    {
        var world = CreateWorld();
        using var undo = new UndoManager(world, new TemporaryUndoStorage(), null, () => { });
        undo.SaveTile(1, 1);
        world.Tiles[1, 1].Wall = 1;
        await undo.SaveUndoAsync("Pencil");

        undo.Undo().ShouldHaveSingleItem();
        await undo.SaveUndoAsync("Empty brush");
        undo.History.ShouldHaveSingleItem().Label.ShouldBe("Pencil");
        undo.RedoCount.ShouldBe(1);

        undo.SaveTile(2, 1);
        world.Tiles[2, 1].Wall = 1;
        await ((IUndoManager)undo).SaveUndoAsync("Fill");
        undo.History.ShouldHaveSingleItem().Label.ShouldBe("Fill");
        undo.RedoCount.ShouldBe(0);
        undo.Redo().ShouldBeEmpty();

        undo.ClearHistory();
        undo.History.ShouldBeEmpty();
        undo.HasHistory.ShouldBeFalse();
        undo.CurrentIndex.ShouldBe(0);
        undo.RedoCount.ShouldBe(0);
    }

    [Test]
    public async Task SnapshotsSurviveImmediatePathReuseAndDisposal()
    {
        var world = CreateWorld();
        Task<byte[]> edit, reverse;
        using (var undo = new UndoManager(world, new TemporaryUndoStorage(), null, () => { }))
        {
            world.Tiles[1, 1].Wall = 1;
            undo.SaveTile(1, 1);
            world.Tiles[1, 1].Wall = 2;
            undo.SaveUndo();
            edit = undo.SnapshotEntryAsync(0);
            undo.Undo();
            reverse = undo.SnapshotEntryAsync(1);
            undo.Redo();
            undo.ClearHistory();
        }

        ReadWall(await edit).ShouldBe((ushort)1);
        ReadWall(await reverse).ShouldBe((ushort)2);

        ushort ReadWall(byte[] bytes)
        {
            using var reader = new BinaryReader(new MemoryStream(bytes));
            return UndoBuffer.ReadUndoTilesFromStream(reader, world.TileFrameImportant).Single().Tile.Wall;
        }
    }

    [Test]
    public async Task RollbackPreservesRedo()
    {
        var world = CreateWorld();
        using var undo = new UndoManager(world, new TemporaryUndoStorage(), null, () => { });
        undo.SaveTile(1, 1);
        world.Tiles[1, 1].Wall = 1;
        undo.SaveUndo();
        undo.Undo();
        undo.SaveTile(2, 1);
        world.Tiles[2, 1].Wall = 2;
        await undo.RollbackPendingAsync();
        world.Tiles[2, 1].Wall.ShouldBe((ushort)0);
        undo.Redo();
        world.Tiles[1, 1].Wall.ShouldBe((ushort)1);
    }

    [Test]
    public void ClearingOneHistoryLeavesOtherDocumentsUndoable()
    {
        var world = CreateWorld();
        var other = CreateWorld();
        using var second = new UndoManager(other, new TemporaryUndoStorage(), null, () => { });
        second.SaveTile(1, 1);
        other.Tiles[1, 1].Wall = 2;
        second.SaveUndo();
        string directory;
        using (var first = new UndoManager(world, new TemporaryUndoStorage(), null, () => { }))
        {
            directory = first.CacheDirectory;
            directory.ShouldNotBe(second.CacheDirectory);
            first.SaveTile(1, 1);
            world.Tiles[1, 1].Wall = 1;
            first.SaveUndo();
            first.ClearHistory().FailedFileCount.ShouldBe(0);
            first.CurrentEditIndex.ShouldBe(0);
            first.SaveTile(1, 1);
            world.Tiles[1, 1].Wall = 3;
            first.SaveUndo();
            first.Undo();
            world.Tiles[1, 1].Wall.ShouldBe((ushort)1);
        }
        Directory.Exists(directory).ShouldBeFalse();
        second.Undo();
        other.Tiles[1, 1].Wall.ShouldBe((ushort)0);
    }
}
