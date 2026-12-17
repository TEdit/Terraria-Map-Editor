using TEdit.Terraria.IO;
using TUnit.Assertions.Enums;
using TEdit.Editor.Clipboard;
using TEdit.Terraria;
using TEdit.Terraria.TModLoader;
using TEdit5.Editor;
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit5.ViewModels.WorldPanels;

namespace TEdit5.Tests.Services;

public class DocumentServiceTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("tedit-documents-");
    private string PathTo(string name) => Path.Combine(_folder.FullName, name);
    private DocumentService Service(int max = 2) =>
        new(new EditorPreferences { MaxBackups = max }, PathTo("autosave"), PathTo("backups"));

    public void Dispose() => _folder.Delete(recursive: true);

    private static async Task<DocumentViewModel> Document(bool modded = false)
    {
        var builder = new NewWorldViewModel();
        builder.Draft.TilesWide = 200;
        builder.Draft.TilesHigh = 450;
        builder.Draft.GroundLevel = 100;
        builder.Draft.RockLevel = 190;
        var world = await builder.CreateAsync(null, CancellationToken.None);
        if (modded)
        {
            world.IsTModLoader = true;
            world.TwldData = new TwldData();
        }
        var tools = new ToolSelectionViewModel([new ArrowTool()]);
        return new(world, tools, tools.TilePicker);
    }

    private static Task Save(DocumentService service, DocumentViewModel doc, string path, string name)
    {
        doc.World.Title = name;
        doc.World.TwldData?.RawTag.Set("generation", name);
        return service.SaveAsync(doc, path, null!);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task OverwrittenAndNewItemFramesKeepIdsAndModDataThroughUndoSaveAndReload()
    {
        var service = Service();
        using var doc = await Document(true);
        var world = doc.World;
        foreach (var (x, id) in new[] { (10, 2), (40, 99) })
        {
            for (int dx = 0; dx < 2; dx++)
            for (int dy = 0; dy < 2; dy++)
                world.Tiles[x + dx, 10 + dy] = new Tile
                {
                    IsActive = true, Type = (ushort)TileType.ItemFrame,
                    U = (short)(dx * 18), V = (short)(dy * 18)
                };
            var entity = TileEntity.CreateForTile(world.Tiles[x, 10], x, 10, id);
            entity.ModName = "TestMod";
            entity.ModItemName = "Item" + id;
            entity.StackSize = 2;
            entity.ModItemData = new();
            entity.ModItemData.Set("marker", id);
            world.TileEntities.Add(entity);
        }
        doc.SelectedSchematic = ClipboardBuffer.GetSelectionBuffer(world, new(10, 10, 2, 2));
        foreach (int x in new[] { 40, 50 })
        {
            doc.StartPaste();
            doc.Paste!.X = x;
            doc.Paste.Y = 10;
            await doc.Paste.AcceptAsync();
        }
        doc.NavigateHistory(0);
        await Assert.That(world.GetTileEntityAtTile(40, 10).Id).IsEqualTo(99);
        await Assert.That(world.GetTileEntityAtTile(40, 10).ModItemData.GetInt("marker")).IsEqualTo(99);
        await Assert.That(world.GetTileEntityAtTile(50, 10)).IsNull();
        doc.NavigateHistory(2);
        var extra = world.GetTileEntityAtTile(50, 10);
        extra.FromItem(new Item(1, 29) { ModPrefixMod = "TestMod", ModPrefixName = "TestPrefix" });
        var path = PathTo("entities.wld");
        await Save(service, doc, path, "frames");
        var loaded = await service.OpenAsync(path, null!);
        var vanilla = loaded.GetTileEntityAtTile(50, 10);
        await Assert.That(vanilla.Id).IsEqualTo(100);
        await Assert.That(vanilla.NetId).IsEqualTo(29);
        await Assert.That(vanilla.ToItem().ModPrefixName).IsEqualTo("TestPrefix");
        foreach (var (x, id) in new[] { (10, 2), (40, 99) })
        {
            var entity = loaded.GetTileEntityAtTile(x, 10);
            await Assert.That(entity.Id).IsEqualTo(id);
            await Assert.That(entity.ModItemName).IsEqualTo("Item2");
            await Assert.That(entity.ToItem().StackSize).IsEqualTo(2);
            await Assert.That(entity.ModItemData.GetInt("marker")).IsEqualTo(2);
        }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task ExternalChangesTrackBothFilesAcrossOpenAutosaveAndSaveAs()
    {
        var service = Service();
        using var doc = await Document(true);
        string path = PathTo("test.wld");
        string sidecar = DocumentService.SidecarPath(path);
        await Save(service, doc, path, "original");
        var loaded = await service.OpenAsync(path, null!);
        using var opened = new DocumentViewModel(loaded, doc.ToolSelection, doc.TilePicker);
        await Assert.That(DocumentService.ExternalChange(opened, path)).IsNull();
        var stamp = File.GetLastWriteTimeUtc(sidecar);
        File.SetLastWriteTimeUtc(sidecar, stamp.AddMinutes(-1));
        await service.AutosaveAsync(opened, null!);
        await Assert.That(DocumentService.ExternalChange(opened, path)).IsEqualTo(sidecar);
        File.SetLastWriteTimeUtc(sidecar, stamp);
        await Assert.That(DocumentService.ExternalChange(opened, path)).IsNull();
        File.Delete(sidecar);
        await Assert.That(DocumentService.ExternalChange(opened, path)).IsEqualTo(sidecar);
        var copy = PathTo("copy.wld");
        await Save(service, opened, copy, "copy");
        await Assert.That(DocumentService.ExternalChange(opened, copy)).IsNull();
        File.SetLastWriteTimeUtc(copy, File.GetLastWriteTimeUtc(copy).AddDays(-1));
        await Assert.That(DocumentService.ExternalChange(opened, copy)).IsEqualTo(copy);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task ExternalSidecarAddedToVanillaWorldIsDetectedEvenWithOldTimestamp()
    {
        var service = Service();
        using var doc = await Document();
        var path = PathTo("test.wld");
        await Save(service, doc, path, "original");
        var sidecar = DocumentService.SidecarPath(path);
        File.WriteAllBytes(sidecar, [1]);
        File.SetLastWriteTimeUtc(sidecar, DateTime.UtcNow.AddDays(-1));
        await Assert.That(DocumentService.ExternalChange(doc, path)).IsEqualTo(sidecar);
        await Save(service, doc, path, "overwrite");
        await Assert.That(DocumentService.ExternalChange(doc, path)).IsNull();
        await Assert.That(File.Exists(sidecar)).IsFalse();
        await Assert.That(File.ReadAllBytes(sidecar + ".TEdit")).IsEquivalentTo(new byte[] { 1 }, CollectionOrdering.Matching);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task AutosaveDoesNotTouchDocumentIdentityRevisionOrDirtyState()
    {
        var service = Service();
        using var doc = await Document(true);
        var path = PathTo("test.wld");
        await Save(service, doc, path, "manual");
        var stamp = doc.World.LastSave;
        var revision = doc.World.FileRevision;
        doc.World.Title = "autosaved";
        doc.World.TwldData.RawTag.Set("generation", "autosaved");
        await service.AutosaveAsync(doc, null!);
        await Assert.That(doc.IsModified).IsTrue();
        await Assert.That(doc.FilePath).IsEqualTo(path);
        await Assert.That(doc.World.LastSave).IsEqualTo(stamp);
        await Assert.That(doc.World.FileRevision).IsEqualTo(revision);
        var autosave = await service.OpenAsync(PathTo("autosave/test.autosave"), null!);
        await Assert.That(autosave.Title).IsEqualTo("autosaved");
        await Assert.That(autosave.TwldData.RawTag.GetString("generation")).IsEqualTo("autosaved");
        await Assert.That((await service.OpenAsync(path, null!)).Title).IsEqualTo("manual");
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task RotatedBackupOpensItsMatchingModDataAndSurvivesRecoverySave()
    {
        var service = Service();
        using var doc = await Document(true);
        var path = PathTo("test.wld");
        foreach (var name in new[] { "discarded", "old", "recent", "current" })
            await Save(service, doc, path, name);
        await Assert.That(File.Exists(path + ".TEdit.3")).IsFalse();
        await Assert.That(File.Exists(PathTo("test.twld.TEdit.3"))).IsFalse();
        string backup = path + ".TEdit.2";
        await Assert.That(DocumentService.CanonicalPath(backup)).IsEqualTo(path);
        await Assert.That((await World.ValidateWorldFileAsync(backup)).IsTModLoader).IsTrue();
        var old = await service.OpenAsync(backup, null!);
        await Assert.That(old.Title).IsEqualTo("old");
        await Assert.That(old.TwldData.RawTag.GetString("generation")).IsEqualTo("old");
        await Assert.That((await service.OpenAsync(path + ".TEdit", null!)).TwldData.RawTag.GetString("generation")).IsEqualTo("recent");
        using var restored = new DocumentViewModel(old, doc.ToolSelection, doc.TilePicker) { OriginalBackupPath = backup };
        await Assert.That(() => service.SaveAsync(restored, backup, null!)).ThrowsExactly<IOException>();
        await Save(service, restored, path, "restored");
        await Assert.That((await service.OpenAsync(backup, null!)).TwldData.RawTag.GetString("generation")).IsEqualTo("old");
        await Assert.That((await service.OpenAsync(path, null!)).Title).IsEqualTo("restored");
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task NumberedBakPrefersMatchingSidecarAndSupportsLegacyFallback()
    {
        var service = Service();
        using var doc = await Document(true);
        var path = PathTo("test.wld");
        await Save(service, doc, path, "old");
        WorldFiles.Copy(path, path + ".bak2");
        File.Copy(path, path + ".bak");
        await Save(service, doc, path, "now");
        await Assert.That((await service.OpenAsync(path + ".bak2", null!)).TwldData.RawTag.GetString("generation")).IsEqualTo("old");
        await Assert.That((await service.OpenAsync(path + ".bak", null!)).TwldData.RawTag.GetString("generation")).IsEqualTo("now");
        await Assert.That((await service.OpenAsync(path, null!)).TwldData.RawTag.GetString("generation")).IsEqualTo("now");
        await Assert.That(DocumentService.CanonicalPath(path + ".bak2")).IsEqualTo(path);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task OpeningCanonicalWorldKeepsOnlyConfiguredSnapshotPairs()
    {
        var service = Service(1);
        using var doc = await Document(true);
        var path = PathTo("test.wld");
        await Save(service, doc, path, "first");
        await service.OpenAsync(path, null!);
        await Save(service, doc, path, "second");
        await service.OpenAsync(path, null!);
        var snapshot = Directory.GetFiles(PathTo("backups"), "*.wld").ShouldHaveSingleItem();
        await Assert.That(Directory.GetFiles(PathTo("backups"), "*.twld")).HasSingleItem();
        await Assert.That((await service.OpenAsync(snapshot, null!)).TwldData.RawTag.GetString("generation")).IsEqualTo("second");
        await Assert.That(File.Exists(snapshot)).IsTrue();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task TruncatedWorldOffersRecoveryOnlyIfTileGridLoaded()
    {
        var service = Service();
        using var doc = await Document();
        string path = PathTo("test.wld");
        await Save(service, doc, path, "recoverable");
        using (var file = File.OpenWrite(path)) file.SetLength(file.Length - 6);
        var error = await Assert.That(() => service.OpenAsync(path, null!)).ThrowsExactly<RecoverableWorldException>();
        await Assert.That(error!.InnerException).IsNotNull();
        await Assert.That(error.World.Title).IsEqualTo(doc.World.Title);
        await Assert.That(error.World.Tiles.Length).IsEqualTo(doc.World.Tiles.Length);
        File.WriteAllBytes(path, []);
        var invalid = await Assert.That(() => service.OpenAsync(path, null!)).Throws<Exception>();
        await Assert.That(invalid).IsNotNull();
        invalid.ShouldNotBeOfType<RecoverableWorldException>();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task PhoneExportCannotReplaceDesktopWorldSidecar()
    {
        var service = Service();
        using var doc = await Document(true);
        await Save(service, doc, PathTo("same.wld"), "desktop");
        var data = File.ReadAllBytes(PathTo("same.twld"));
        var phone = new SaveTarget(0, true, WinPhone: true);
        await Assert.That(() => service.SaveAsync(doc, PathTo("same.world"), null!, phone)).ThrowsExactly<IOException>();
        await Assert.That(File.ReadAllBytes(PathTo("same.twld")).AsSpan().SequenceEqual(data)).IsTrue();
        await Assert.That(doc.World.IsWinPhone).IsFalse();
        await Assert.That(doc.FilePath).IsEqualTo(PathTo("same.wld"));
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task ModSerializationFailureDoesNotChangeEitherFileOrRevision()
    {
        var service = Service();
        using var doc = await Document(true);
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

    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments("test.wld")]
    [Arguments("test.twld")]
    public async Task AChangeWhileSavingIsKept(string changed)
    {
        var service = Service();
        using var doc = await Document(true);
        string path = PathTo("test.wld");
        await Save(service, doc, path, "original");
        using var model = new MainWindowViewModel(service, doc.ToolSelection);
        model.ReplaceDocument(doc);
        var editor = new TEdit.Mcp.McpEditor(model);
        await Assert.That(editor.WorldOperations.Document).IsSameReferenceAs(doc);
        string other = PathTo(changed == "test.wld" ? "test.twld" : "test.wld");
        var untouched = File.ReadAllBytes(other);
        byte[] external = [1, 2, 3];
        bool wrote = false;
        // The writer raises the revision after the first checks, while it fills the staged file.
        doc.World.PropertyChanged += (_, args) =>
        {
            if (wrote || args.PropertyName != nameof(World.FileRevision)) return;
            wrote = true;
            File.WriteAllBytes(PathTo(changed), external);
        };
        await Assert.That(await editor.SaveUnattendedAsync()).IsEqualTo("file_changed");
        await Assert.That(wrote).IsTrue();
        await Assert.That(File.ReadAllBytes(PathTo(changed)).AsSpan().SequenceEqual(external)).IsTrue();
        await Assert.That(File.ReadAllBytes(other).AsSpan().SequenceEqual(untouched)).IsTrue();
        await Assert.That(Directory.GetDirectories(_folder.FullName, ".tedit-*")).IsEmpty();
        editor.Detach();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task OnlySavingAsAVersionConvertsAPhoneWorld()
    {
        var service = Service();
        using var doc = await Document();
        string phone = PathTo("phone.world");
        await service.SaveAsync(doc, phone, null!, new SaveTarget(0, true, WinPhone: true));
        await Assert.That(DocumentService.CanSaveInPlace(doc)).IsTrue();
        await Save(service, doc, phone, "regular");
        await Assert.That(World.LoadWorld(phone).World.IsWinPhone).IsTrue();

        // A failed conversion leaves the open world as it was.
        var desktop = new SaveTarget(279, true);
        Directory.CreateDirectory(PathTo("blocked.wld"));
        await Assert.That(() => service.SaveAsync(doc, PathTo("blocked.wld"), null!, desktop)).Throws<Exception>();
        await Assert.That(doc.World.IsWinPhone).IsTrue();

        string path = PathTo("desktop.wld");
        await service.SaveAsync(doc, path, null!, desktop);
        await Assert.That(World.LoadWorld(path).World.IsWinPhone).IsFalse();
        await Save(service, doc, path, "later");
        var saved = World.LoadWorld(path).World;
        await Assert.That(saved.IsWinPhone).IsFalse();
        await Assert.That(saved.Title).IsEqualTo("later");
        await Assert.That(DocumentService.CanSaveInPlace(doc)).IsTrue();
        doc.FilePath = phone;
        await Assert.That(DocumentService.CanSaveInPlace(doc)).IsFalse();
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
        File.WriteAllText(DocumentService.SidecarPath(staged.StagedWorld), "new sidecar");
        var failure = await Assert.That(() => staged.Publish()).Throws<Exception>();
        await Assert.That(failure is IOException or UnauthorizedAccessException).IsTrue();
        await Assert.That(File.ReadAllText(PathTo("locked.twld"))).IsEqualTo("before");
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task PhoneConversionAdoptsFormatOnlyAfterSuccessfulPublication()
    {
        var service = Service();
        using var doc = await Document();
        var version = doc.World.Version;
        var stamp = doc.World.LastSave;
        var phone = new SaveTarget(0, true, WinPhone: true);
        Directory.CreateDirectory(PathTo("blocked.world"));
        doc.MarkModified();
        var failure = await Assert.That(() => service.SaveAsync(doc, PathTo("blocked.world"), null!, phone)).Throws<Exception>();
        await Assert.That(failure is IOException or UnauthorizedAccessException).IsTrue();
        await Assert.That(doc.World.IsWinPhone).IsFalse();
        await Assert.That(doc.World.Version).IsEqualTo(version);
        await Assert.That(doc.World.LastSave).IsEqualTo(stamp);
        await Assert.That(doc.IsModified).IsTrue();
        await service.SaveAsync(doc, PathTo("converted.world"), null!, phone);
        await Assert.That(doc.World.IsWinPhone).IsTrue();
        await Assert.That(doc.IsModified).IsFalse();
        await Assert.That((await service.OpenAsync(PathTo("converted.world"), null!)).IsWinPhone).IsTrue();
    }
}
