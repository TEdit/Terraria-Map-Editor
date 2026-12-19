using TEdit.Common.IO;
using TEdit.Editor;
using TEdit.Editor.Session;
using TEdit.Editor.Undo;
using TEdit.Terraria;
using TEdit.Terraria.IO;
using TEdit.Terraria.TModLoader;
using TUnit.Assertions.Enums;

namespace TEdit5.Tests.Session;

public class SessionFilesTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("tedit-session-");
    private string PathTo(string name) => Path.Combine(_folder.FullName, name);
    private SessionFiles Service(int max = 2) => new(PathTo("autosave"), PathTo("backups"), max);
    public void Dispose() => _folder.Delete(recursive: true);

    private static EditorSession Document(bool modded = false)
    {
        var draft = WorldGenerator.CreateDraft(["Normal", "Large", "Labyrinth"]);
        draft.TilesWide = 200;
        draft.TilesHigh = 450;
        draft.GroundLevel = 100;
        draft.RockLevel = 190;
        var world = new WorldGenerator().Generate(draft);
        if (modded)
        {
            world.IsTModLoader = true;
            world.TwldData = new TwldData();
        }
        return new(world, new(), new TemporaryUndoStorage());
    }

    private static Task Save(SessionFiles service, EditorSession doc, string path, string name)
    {
        doc.World.Title = name;
        doc.World.TwldData?.RawTag.Set("generation", name);
        return service.SaveAsync(doc, path);
    }

    [Test]
    public async Task UnattendedLoadNeverPromptsOrReplacesUnsavedWork()
    {
        var files = Service();
        using var doc = Document();
        string path = PathTo("world.wld");
        await Save(files, doc, path, "saved");
        var loaded = await files.LoadAsync(path, unattended: true);
        loaded.Result.ShouldBe(WorldLoadResult.Loaded);
        loaded.World!.Title.ShouldBe("saved");
        int checks = 0;
        var changed = await files.LoadAsync(path, unattended: true, hasUnsavedChanges: () => ++checks == 2);
        changed.Result.ShouldBe(WorldLoadResult.ConfirmationRequired);
        changed.World.ShouldBeNull();
        TwldFile.Save(path, new TwldData { RawTag = new TagCompound { ["test"] = 42 } });
        var blocked = await files.LoadAsync(path, unattended: true, confirm: (_, _) => throw new InvalidOperationException());
        blocked.Result.ShouldBe(WorldLoadResult.ConfirmationRequired);
        blocked.World.ShouldBeNull();
        var declined = await files.LoadAsync(path, false, confirm: (_, _) => Task.FromResult(false));
        declined.Declined.ShouldBeTrue();
        var accepted = await files.LoadAsync(path, false, confirm: (_, _) => Task.FromResult(true));
        accepted.World!.TwldData.ShouldNotBeNull();
        (await files.LoadAsync(path + ".missing", true)).Result.ShouldBe(WorldLoadResult.Failed);
    }

    [Test]
    public async Task InPlaceSaveChecksTheSamePairThatWasConfirmed()
    {
        var files = Service();
        using var doc = Document();
        WorldSave.TryUnattended(doc, out _).ShouldBe(SaveRefusal.PathRequired);
        var path = PathTo("saved.wld");
        await Save(files, doc, path, "saved");
        WorldSave.TryUnattended(doc, out _).ShouldBe(SaveRefusal.None);
        using var another = Document();
        var original = WorldSave.InPlace(doc);
        await Assert.That(() => files.SaveAsync(another, original)).Throws<IOException>();
        var sidecar = SessionFiles.SidecarPath(path);
        File.WriteAllBytes(sidecar, [1]);
        WorldSave.TryUnattended(doc, out _).ShouldBe(SaveRefusal.FileChanged);
        var save = WorldSave.InPlace(doc);
        save.ChangedPath.ShouldBe(sidecar);
        File.WriteAllBytes(sidecar, [2, 3]);
        await Assert.That(() => files.SaveAsync(doc, save)).Throws<WorldFileChangedException>();
        File.ReadAllBytes(sidecar).ShouldBe(new byte[] { 2, 3 });
        WorldSave.SaveAs(doc, path).ChangedPath.ShouldBeNull();
    }

    [Test]
    public async Task SaveAsInfersPhoneAndDesktopFormatsUnlessAnExplicitVersionWasChosen()
    {
        using var doc = Document();
        var files = Service();
        var phone = WorldSave.SaveAs(doc, PathTo("phone.world"));
        phone.Target!.WinPhone.ShouldBeTrue();
        await files.SaveAsync(doc, phone);
        WorldSave.InPlace(doc).Target.ShouldBeNull();
        WorldSave.TryUnattended(doc, out _).ShouldBe(SaveRefusal.PathRequired);
        var desktop = WorldSave.SaveAs(doc, PathTo("desktop.wld"));
        desktop.Target!.Version.ShouldBe((int)doc.World.Version);
        desktop.Target.WinPhone.ShouldBeFalse();
        var explicitTarget = new SaveTarget(279, false);
        WorldSave.SaveAs(doc, phone.Path, explicitTarget).Target.ShouldBeSameAs(explicitTarget);
    }

    [Test]
    public async Task AutosaveCheckpointWaitsForHostPersistence()
    {
        var files = Service();
        using var doc = Document();
        doc.MarkModified();
        await Assert.That(() => files.AutosaveAsync(doc, persist: () => Task.FromException<bool>(new IOException())))
            .Throws<IOException>();
        doc.NeedsAutosave.ShouldBeTrue();
        await files.AutosaveAsync(doc, persist: () => Task.FromResult(false));
        doc.NeedsAutosave.ShouldBeTrue();
        await files.AutosaveAsync(doc, persist: () => Task.FromResult(true));
        doc.NeedsAutosave.ShouldBeFalse();
        doc.IsModified.ShouldBeTrue();
        doc.FilePath.ShouldBeNull();
        doc.Operations.IsBusy.ShouldBeFalse();
    }

    [Test]
    public async Task AutosavingARecoveredSessionProtectsTheSource()
    {
        var files = Service();
        using var doc = Document();
        await Save(files, doc, PathTo("test.wld"), "before");
        await files.AutosaveAsync(doc);
        var source = PathTo("autosave/test.autosave");
        (doc.FilePath, doc.OriginalBackupPath) = files.Identify(source);
        doc.OriginalBackupPath.ShouldBe(source);
        SessionFiles.CanSaveInPlace(doc).ShouldBeFalse();
        doc.World.Title = "after";
        await files.AutosaveAsync(doc);
        (await files.OpenAsync(source)).Title.ShouldBe("before");
        (await files.OpenAsync(PathTo("autosave/test.recovered.autosave"))).Title.ShouldBe("after");
        files.Identify(PathTo("backups/test.wld")).OriginalBackupPath.ShouldNotBeNull();
        files.Identify(PathTo("autosave/test.wld")).OriginalBackupPath.ShouldNotBeNull();
    }

    [Test]
    public async Task ExternalChangesTrackBothFilesAcrossOpenAutosaveAndSaveAs()
    {
        var service = Service();
        using var doc = Document(true);
        string path = PathTo("test.wld");
        string sidecar = SessionFiles.SidecarPath(path);
        await Save(service, doc, path, "original");
        var loaded = await service.OpenAsync(path);
        using var opened = new EditorSession(loaded, new(), new TemporaryUndoStorage());
        await Assert.That(SessionFiles.ExternalChange(opened, path)).IsNull();
        var stamp = File.GetLastWriteTimeUtc(sidecar);
        File.SetLastWriteTimeUtc(sidecar, stamp.AddMinutes(-1));
        await service.AutosaveAsync(opened);
        await Assert.That(SessionFiles.ExternalChange(opened, path)).IsEqualTo(sidecar);
        File.SetLastWriteTimeUtc(sidecar, stamp);
        await Assert.That(SessionFiles.ExternalChange(opened, path)).IsNull();
        File.Delete(sidecar);
        await Assert.That(SessionFiles.ExternalChange(opened, path)).IsEqualTo(sidecar);
        var copy = PathTo("copy.wld");
        await Save(service, opened, copy, "copy");
        await Assert.That(SessionFiles.ExternalChange(opened, copy)).IsNull();
        File.SetLastWriteTimeUtc(copy, File.GetLastWriteTimeUtc(copy).AddDays(-1));
        await Assert.That(SessionFiles.ExternalChange(opened, copy)).IsEqualTo(copy);
    }

    [Test]
    public async Task ExternalSidecarAddedToVanillaWorldIsDetectedEvenWithOldTimestamp()
    {
        var service = Service();
        using var doc = Document();
        var path = PathTo("test.wld");
        await Save(service, doc, path, "original");
        var sidecar = SessionFiles.SidecarPath(path);
        File.WriteAllBytes(sidecar, [1]);
        File.SetLastWriteTimeUtc(sidecar, DateTime.UtcNow.AddDays(-1));
        await Assert.That(SessionFiles.ExternalChange(doc, path)).IsEqualTo(sidecar);
        doc.World.Title = "overwrite";
        var confirmed = WorldSave.InPlace(doc);
        confirmed.ChangedPath.ShouldBe(sidecar);
        await service.SaveAsync(doc, confirmed);
        await Assert.That(SessionFiles.ExternalChange(doc, path)).IsNull();
        await Assert.That(File.Exists(sidecar)).IsFalse();
        await Assert.That(File.ReadAllBytes(sidecar + ".TEdit")).IsEquivalentTo(new byte[] { 1 }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task AutosaveDoesNotTouchDocumentIdentityRevisionOrDirtyState()
    {
        var service = Service();
        using var doc = Document(true);
        var path = PathTo("test.wld");
        await Save(service, doc, path, "manual");
        var stamp = doc.World.LastSave;
        var revision = doc.World.FileRevision;
        doc.World.Title = "autosaved";
        doc.World.TwldData.RawTag.Set("generation", "autosaved");
        await service.AutosaveAsync(doc);
        await Assert.That(doc.IsModified).IsTrue();
        await Assert.That(doc.FilePath).IsEqualTo(path);
        await Assert.That(doc.World.LastSave).IsEqualTo(stamp);
        await Assert.That(doc.World.FileRevision).IsEqualTo(revision);
        var autosave = await service.OpenAsync(PathTo("autosave/test.autosave"));
        await Assert.That(autosave.Title).IsEqualTo("autosaved");
        await Assert.That(autosave.TwldData.RawTag.GetString("generation")).IsEqualTo("autosaved");
        await Assert.That((await service.OpenAsync(path)).Title).IsEqualTo("manual");
    }

    [Test]
    public async Task RotatedBackupOpensItsMatchingModDataAndSurvivesRecoverySave()
    {
        var service = Service();
        using var doc = Document(true);
        var path = PathTo("test.wld");
        foreach (var name in new[] { "discarded", "old", "recent", "current" })
            await Save(service, doc, path, name);
        await Assert.That(File.Exists(path + ".TEdit.3")).IsFalse();
        await Assert.That(File.Exists(PathTo("test.twld.TEdit.3"))).IsFalse();
        string backup = path + ".TEdit.2";
        await Assert.That(SessionFiles.CanonicalPath(backup)).IsEqualTo(path);
        await Assert.That((await World.ValidateWorldFileAsync(backup)).IsTModLoader).IsTrue();
        var old = await service.OpenAsync(backup);
        await Assert.That(old.Title).IsEqualTo("old");
        await Assert.That(old.TwldData.RawTag.GetString("generation")).IsEqualTo("old");
        await Assert.That((await service.OpenAsync(path + ".TEdit")).TwldData.RawTag.GetString("generation")).IsEqualTo("recent");
        using var restored = new EditorSession(old, new(), new TemporaryUndoStorage()) { OriginalBackupPath = backup };
        await Assert.That(() => service.SaveAsync(restored, backup)).ThrowsExactly<IOException>();
        await Save(service, restored, path, "restored");
        await Assert.That((await service.OpenAsync(backup)).TwldData.RawTag.GetString("generation")).IsEqualTo("old");
        await Assert.That((await service.OpenAsync(path)).Title).IsEqualTo("restored");
    }

    [Test]
    public async Task NumberedBakPrefersMatchingSidecarAndSupportsLegacyFallback()
    {
        var service = Service();
        using var doc = Document(true);
        var path = PathTo("test.wld");
        await Save(service, doc, path, "old");
        WorldFiles.Copy(path, path + ".bak2");
        File.Copy(path, path + ".bak");
        await Save(service, doc, path, "now");
        await Assert.That((await service.OpenAsync(path + ".bak2")).TwldData.RawTag.GetString("generation")).IsEqualTo("old");
        await Assert.That((await service.OpenAsync(path + ".bak")).TwldData.RawTag.GetString("generation")).IsEqualTo("now");
        await Assert.That((await service.OpenAsync(path)).TwldData.RawTag.GetString("generation")).IsEqualTo("now");
        await Assert.That(SessionFiles.CanonicalPath(path + ".bak2")).IsEqualTo(path);
    }

    [Test]
    public async Task OpeningCanonicalWorldKeepsOnlyConfiguredSnapshotPairs()
    {
        var service = Service(1);
        using var doc = Document(true);
        var path = PathTo("test.wld");
        await Save(service, doc, path, "first");
        await service.OpenAsync(path);
        await Save(service, doc, path, "second");
        await service.OpenAsync(path);
        var snapshot = Directory.GetFiles(PathTo("backups"), "*.wld").ShouldHaveSingleItem();
        await Assert.That(Directory.GetFiles(PathTo("backups"), "*.twld")).HasSingleItem();
        await Assert.That((await service.OpenAsync(snapshot)).TwldData.RawTag.GetString("generation")).IsEqualTo("second");
        await Assert.That(File.Exists(snapshot)).IsTrue();
    }

    [Test]
    public async Task TruncatedWorldOffersRecoveryOnlyIfTileGridLoaded()
    {
        var service = Service();
        using var doc = Document();
        string path = PathTo("test.wld");
        await Save(service, doc, path, "recoverable");
        using (var file = File.OpenWrite(path)) file.SetLength(file.Length - 6);
        var error = await Assert.That(() => service.OpenAsync(path)).ThrowsExactly<RecoverableWorldException>();
        await Assert.That(error!.InnerException).IsNotNull();
        await Assert.That(error.World.Title).IsEqualTo(doc.World.Title);
        await Assert.That(error.World.Tiles.Length).IsEqualTo(doc.World.Tiles.Length);
        File.WriteAllBytes(path, []);
        var invalid = await Assert.That(() => service.OpenAsync(path)).Throws<Exception>();
        await Assert.That(invalid).IsNotNull();
        invalid.ShouldNotBeOfType<RecoverableWorldException>();
    }

    [Test]
    public async Task PhoneExportCannotReplaceDesktopWorldSidecar()
    {
        var service = Service();
        using var doc = Document(true);
        await Save(service, doc, PathTo("same.wld"), "desktop");
        var data = File.ReadAllBytes(PathTo("same.twld"));
        var phone = new SaveTarget(0, true, WinPhone: true);
        await Assert.That(() => service.SaveAsync(doc, PathTo("same.world"), target: phone)).ThrowsExactly<IOException>();
        await Assert.That(File.ReadAllBytes(PathTo("same.twld")).AsSpan().SequenceEqual(data)).IsTrue();
        await Assert.That(doc.World.IsWinPhone).IsFalse();
        await Assert.That(doc.FilePath).IsEqualTo(PathTo("same.wld"));
    }

    [Test]
    public async Task ModSerializationFailureDoesNotChangeEitherFileOrRevision()
    {
        var service = Service();
        using var doc = Document(true);
        string path = PathTo("test.wld");
        await Save(service, doc, path, "before");
        var revision = doc.World.FileRevision;
        var stamp = doc.World.LastSave;
        var world = File.ReadAllBytes(path);
        var sidecar = File.ReadAllBytes(PathTo("test.twld"));
        doc.World.TwldData.RawTag.Set("unsupported", new object());
        await Assert.That(() => Save(service, doc, path, "after")).Throws<IOException>();
        await Assert.That(File.ReadAllBytes(path).AsSpan().SequenceEqual(world)).IsTrue();
        await Assert.That(File.ReadAllBytes(PathTo("test.twld")).AsSpan().SequenceEqual(sidecar)).IsTrue();
        await Assert.That(doc.IsModified).IsTrue();
        await Assert.That(doc.World.FileRevision).IsEqualTo(revision);
        await Assert.That(doc.World.LastSave).IsEqualTo(stamp);
        await Assert.That(Directory.GetDirectories(_folder.FullName, ".tedit-*")).IsEmpty();
    }

    [Test]
    public async Task OnlySavingAsAVersionConvertsAPhoneWorld()
    {
        var service = Service();
        using var doc = Document();
        string phone = PathTo("phone.world");
        await service.SaveAsync(doc, phone, target: new SaveTarget(0, true, WinPhone: true));
        await Assert.That(SessionFiles.CanSaveInPlace(doc)).IsTrue();
        await Save(service, doc, phone, "regular");
        await Assert.That(World.LoadWorld(phone).World.IsWinPhone).IsTrue();

        // A failed conversion leaves the open world as it was.
        var desktop = new SaveTarget(279, true);
        Directory.CreateDirectory(PathTo("blocked.wld"));
        await Assert.That(() => service.SaveAsync(doc, PathTo("blocked.wld"), target: desktop)).Throws<Exception>();
        await Assert.That(doc.World.IsWinPhone).IsTrue();

        string path = PathTo("desktop.wld");
        await service.SaveAsync(doc, path, target: desktop);
        await Assert.That(World.LoadWorld(path).World.IsWinPhone).IsFalse();
        await Save(service, doc, path, "later");
        var saved = World.LoadWorld(path).World;
        await Assert.That(saved.IsWinPhone).IsFalse();
        await Assert.That(saved.Title).IsEqualTo("later");
        await Assert.That(SessionFiles.CanSaveInPlace(doc)).IsTrue();
        doc.FilePath = phone;
        await Assert.That(SessionFiles.CanSaveInPlace(doc)).IsFalse();
        await Assert.That(World.LoadWorld(phone).World.Title).IsEqualTo("regular");
    }

    [Test]
    public async Task FailedWorldPublishRestoresPreviousSidecar()
    {
        string path = PathTo("locked.wld");
        Directory.CreateDirectory(path);
        File.WriteAllText(PathTo("locked.twld"), "before");
        using var staged = new WorldFiles(path);
        File.WriteAllText(staged.StagedWorld, "new world");
        File.WriteAllText(SessionFiles.SidecarPath(staged.StagedWorld), "new sidecar");
        var failure = await Assert.That(() => staged.Publish()).Throws<Exception>();
        await Assert.That(failure is IOException or UnauthorizedAccessException).IsTrue();
        await Assert.That(File.ReadAllText(PathTo("locked.twld"))).IsEqualTo("before");
    }

    [Test]
    public async Task PhoneConversionAdoptsFormatOnlyAfterSuccessfulPublication()
    {
        var service = Service();
        using var doc = Document();
        var version = doc.World.Version;
        var stamp = doc.World.LastSave;
        var phone = new SaveTarget(0, true, WinPhone: true);
        Directory.CreateDirectory(PathTo("blocked.world"));
        doc.MarkModified();
        var failure = await Assert.That(() => service.SaveAsync(doc, PathTo("blocked.world"), target: phone)).Throws<Exception>();
        await Assert.That(failure is IOException or UnauthorizedAccessException).IsTrue();
        await Assert.That(doc.World.IsWinPhone).IsFalse();
        await Assert.That(doc.World.Version).IsEqualTo(version);
        await Assert.That(doc.World.LastSave).IsEqualTo(stamp);
        await Assert.That(doc.IsModified).IsTrue();
        await service.SaveAsync(doc, PathTo("converted.world"), target: phone);
        await Assert.That(doc.World.IsWinPhone).IsTrue();
        await Assert.That(doc.IsModified).IsFalse();
        await Assert.That((await service.OpenAsync(PathTo("converted.world"))).IsWinPhone).IsTrue();
    }
}
