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
        int notifications = 0;
        doc.Saved += () => notifications++;
        await Save(service, doc, path, "frames");
        notifications.ShouldBe(1);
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
}
