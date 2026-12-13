using Avalonia.Headless.XUnit;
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

    [AvaloniaFact]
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
        Assert.Equal(99, world.GetTileEntityAtTile(40, 10).Id);
        Assert.Equal(99, world.GetTileEntityAtTile(40, 10).ModItemData.GetInt("marker"));
        Assert.Null(world.GetTileEntityAtTile(50, 10));
        doc.NavigateHistory(2);
        var extra = world.GetTileEntityAtTile(50, 10);
        extra.FromItem(new Item(1, 29) { ModPrefixMod = "TestMod", ModPrefixName = "TestPrefix" });
        var path = PathTo("entities.wld");
        await Save(service, doc, path, "frames");
        var loaded = await service.OpenAsync(path, null!);
        var vanilla = loaded.GetTileEntityAtTile(50, 10);
        Assert.Equal(100, vanilla.Id);
        Assert.Equal(29, vanilla.NetId);
        Assert.Equal("TestPrefix", vanilla.ToItem().ModPrefixName);
        foreach (var (x, id) in new[] { (10, 2), (40, 99) })
        {
            var entity = loaded.GetTileEntityAtTile(x, 10);
            Assert.Equal(id, entity.Id);
            Assert.Equal("Item2", entity.ModItemName);
            Assert.Equal(2, entity.ToItem().StackSize);
            Assert.Equal(2, entity.ModItemData.GetInt("marker"));
        }
    }

    [AvaloniaFact]
    public async Task ExternalChangesTrackBothFilesAcrossOpenAutosaveAndSaveAs()
    {
        var service = Service();
        using var doc = await Document(true);
        string path = PathTo("test.wld");
        string sidecar = DocumentService.SidecarPath(path);
        await Save(service, doc, path, "original");
        var loaded = await service.OpenAsync(path, null!);
        using var opened = new DocumentViewModel(loaded, doc.ToolSelection, doc.TilePicker);
        Assert.Null(DocumentService.ExternalChange(opened, path));
        var stamp = File.GetLastWriteTimeUtc(sidecar);
        File.SetLastWriteTimeUtc(sidecar, stamp.AddMinutes(-1));
        await service.AutosaveAsync(opened, null!);
        Assert.Equal(sidecar, DocumentService.ExternalChange(opened, path));
        File.SetLastWriteTimeUtc(sidecar, stamp);
        Assert.Null(DocumentService.ExternalChange(opened, path));
        File.Delete(sidecar);
        Assert.Equal(sidecar, DocumentService.ExternalChange(opened, path));
        var copy = PathTo("copy.wld");
        await Save(service, opened, copy, "copy");
        Assert.Null(DocumentService.ExternalChange(opened, copy));
        File.SetLastWriteTimeUtc(copy, File.GetLastWriteTimeUtc(copy).AddDays(-1));
        Assert.Equal(copy, DocumentService.ExternalChange(opened, copy));
    }

    [AvaloniaFact]
    public async Task ExternalSidecarAddedToVanillaWorldIsDetectedEvenWithOldTimestamp()
    {
        var service = Service();
        using var doc = await Document();
        var path = PathTo("test.wld");
        await Save(service, doc, path, "original");
        var sidecar = DocumentService.SidecarPath(path);
        File.WriteAllBytes(sidecar, [1]);
        File.SetLastWriteTimeUtc(sidecar, DateTime.UtcNow.AddDays(-1));
        Assert.Equal(sidecar, DocumentService.ExternalChange(doc, path));
        await Save(service, doc, path, "overwrite");
        Assert.Null(DocumentService.ExternalChange(doc, path));
        Assert.False(File.Exists(sidecar));
        Assert.Equal(new byte[] { 1 }, File.ReadAllBytes(sidecar + ".TEdit"));
    }

    [AvaloniaFact]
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
        Assert.True(doc.IsModified);
        Assert.Equal(path, doc.FilePath);
        Assert.Equal(stamp, doc.World.LastSave);
        Assert.Equal(revision, doc.World.FileRevision);
        var autosave = await service.OpenAsync(PathTo("autosave/test.autosave"), null!);
        Assert.Equal("autosaved", autosave.Title);
        Assert.Equal("autosaved", autosave.TwldData.RawTag.GetString("generation"));
        Assert.Equal("manual", (await service.OpenAsync(path, null!)).Title);
    }

    [AvaloniaFact]
    public async Task RotatedBackupOpensItsMatchingModDataAndSurvivesRecoverySave()
    {
        var service = Service();
        using var doc = await Document(true);
        var path = PathTo("test.wld");
        foreach (var name in new[] { "discarded", "old", "recent", "current" })
            await Save(service, doc, path, name);
        Assert.False(File.Exists(path + ".TEdit.3"));
        Assert.False(File.Exists(PathTo("test.twld.TEdit.3")));
        string backup = path + ".TEdit.2";
        Assert.Equal(path, DocumentService.CanonicalPath(backup));
        Assert.True((await World.ValidateWorldFileAsync(backup)).IsTModLoader);
        var old = await service.OpenAsync(backup, null!);
        Assert.Equal("old", old.Title);
        Assert.Equal("old", old.TwldData.RawTag.GetString("generation"));
        Assert.Equal("recent", (await service.OpenAsync(path + ".TEdit", null!)).TwldData.RawTag.GetString("generation"));
        using var restored = new DocumentViewModel(old, doc.ToolSelection, doc.TilePicker) { OriginalBackupPath = backup };
        await Assert.ThrowsAsync<IOException>(() => service.SaveAsync(restored, backup, null!));
        await Save(service, restored, path, "restored");
        Assert.Equal("old", (await service.OpenAsync(backup, null!)).TwldData.RawTag.GetString("generation"));
        Assert.Equal("restored", (await service.OpenAsync(path, null!)).Title);
    }

    [AvaloniaFact]
    public async Task NumberedBakPrefersMatchingSidecarAndSupportsLegacyFallback()
    {
        var service = Service();
        using var doc = await Document(true);
        var path = PathTo("test.wld");
        await Save(service, doc, path, "old");
        WorldFiles.Copy(path, path + ".bak2");
        File.Copy(path, path + ".bak");
        await Save(service, doc, path, "now");
        Assert.Equal("old", (await service.OpenAsync(path + ".bak2", null!)).TwldData.RawTag.GetString("generation"));
        Assert.Equal("now", (await service.OpenAsync(path + ".bak", null!)).TwldData.RawTag.GetString("generation"));
        Assert.Equal("now", (await service.OpenAsync(path, null!)).TwldData.RawTag.GetString("generation"));
        Assert.Equal(path, DocumentService.CanonicalPath(path + ".bak2"));
    }

    [AvaloniaFact]
    public async Task OpeningCanonicalWorldKeepsOnlyConfiguredSnapshotPairs()
    {
        var service = Service(1);
        using var doc = await Document(true);
        var path = PathTo("test.wld");
        await Save(service, doc, path, "first");
        await service.OpenAsync(path, null!);
        await Save(service, doc, path, "second");
        await service.OpenAsync(path, null!);
        var snapshot = Assert.Single(Directory.GetFiles(PathTo("backups"), "*.wld"));
        Assert.Single(Directory.GetFiles(PathTo("backups"), "*.twld"));
        Assert.Equal("second", (await service.OpenAsync(snapshot, null!)).TwldData.RawTag.GetString("generation"));
        Assert.True(File.Exists(snapshot));
    }

    [AvaloniaFact]
    public async Task TruncatedWorldOffersRecoveryOnlyIfTileGridLoaded()
    {
        var service = Service();
        using var doc = await Document();
        string path = PathTo("test.wld");
        await Save(service, doc, path, "recoverable");
        using (var file = File.OpenWrite(path)) file.SetLength(file.Length - 6);
        var error = await Assert.ThrowsAsync<RecoverableWorldException>(() => service.OpenAsync(path, null!));
        Assert.NotNull(error.InnerException);
        Assert.Equal(doc.World.Title, error.World.Title);
        Assert.Equal(doc.World.Tiles.Length, error.World.Tiles.Length);
        File.WriteAllBytes(path, []);
        var invalid = await Record.ExceptionAsync(() => service.OpenAsync(path, null!));
        Assert.NotNull(invalid);
        Assert.IsNotType<RecoverableWorldException>(invalid);
    }

    [AvaloniaFact]
    public async Task PhoneExportCannotReplaceDesktopWorldSidecar()
    {
        var service = Service();
        using var doc = await Document(true);
        await Save(service, doc, PathTo("same.wld"), "desktop");
        var data = File.ReadAllBytes(PathTo("same.twld"));
        var phone = new SaveTarget(0, true, WinPhone: true);
        await Assert.ThrowsAsync<IOException>(() => service.SaveAsync(doc, PathTo("same.world"), null!, phone));
        Assert.Equal(data, File.ReadAllBytes(PathTo("same.twld")));
        Assert.False(doc.World.IsWinPhone);
        Assert.Equal(PathTo("same.wld"), doc.FilePath);
    }

    [AvaloniaFact]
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
        await Assert.ThrowsAnyAsync<IOException>(() => Save(service, doc, path, "after"));
        Assert.Equal(world, File.ReadAllBytes(path));
        Assert.Equal(sidecar, File.ReadAllBytes(PathTo("test.twld")));
        Assert.True(doc.IsModified);
        Assert.Equal(revision, doc.World.FileRevision);
        Assert.Equal(stamp, doc.World.LastSave);
        Assert.Empty(Directory.GetDirectories(_folder.FullName, ".tedit-*"));
    }

    [Fact]
    public void FailedWorldPublishRestoresPreviousSidecar()
    {
        string path = PathTo("locked.wld");
        Directory.CreateDirectory(path);
        File.WriteAllText(PathTo("locked.twld"), "before");
        using var staged = new WorldFiles(path);
        File.WriteAllText(staged.StagedWorld, "new world");
        File.WriteAllText(DocumentService.SidecarPath(staged.StagedWorld), "new sidecar");
        Assert.True(Record.Exception(() => staged.Publish()) is IOException or UnauthorizedAccessException);
        Assert.Equal("before", File.ReadAllText(PathTo("locked.twld")));
    }

    [AvaloniaFact]
    public async Task PhoneConversionAdoptsFormatOnlyAfterSuccessfulPublication()
    {
        var service = Service();
        using var doc = await Document();
        var version = doc.World.Version;
        var stamp = doc.World.LastSave;
        var phone = new SaveTarget(0, true, WinPhone: true);
        Directory.CreateDirectory(PathTo("blocked.world"));
        doc.MarkModified();
        var failure = await Record.ExceptionAsync(() => service.SaveAsync(doc, PathTo("blocked.world"), null!, phone));
        Assert.True(failure is IOException or UnauthorizedAccessException);
        Assert.False(doc.World.IsWinPhone);
        Assert.Equal(version, doc.World.Version);
        Assert.Equal(stamp, doc.World.LastSave);
        Assert.True(doc.IsModified);
        await service.SaveAsync(doc, PathTo("converted.world"), null!, phone);
        Assert.True(doc.World.IsWinPhone);
        Assert.False(doc.IsModified);
        Assert.True((await service.OpenAsync(PathTo("converted.world"), null!)).IsWinPhone);
    }
}
