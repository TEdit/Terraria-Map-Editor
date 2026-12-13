using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using TEdit.Terraria;
using TEdit.Terraria.Objects;
using TEdit.Terraria.TModLoader;
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Inspect;
using TEdit5.Views;
using TEdit5.Views.Inspect;
using TEdit5.Views.Tools;

namespace TEdit5.Tests.Inspect;

public class ModPreviewTests
{
    [Test]
    public async Task SharedVirtualIdsAreScopedToTheirWorldAndCategory()
    {
        const ushort id = 30001;
        var world = new TwldData
        {
            TileMap = [new() { ModName = "Test", Name = "CoralTile" }],
            WallMap = [new() { ModName = "Test", Name = "Stone" }],
            VirtualTileIdToMapIndex = { [id] = 0 },
            VirtualWallIdToMapIndex = { [id] = 0 }
        };
        var tile = ModPreviewKey.ForMaterial("Tile", id, -1, -1, world);
        await Assert.That(tile).IsEqualTo(new ModPreviewKey("Test", "Tiles", "CoralTile", new PixelRect(18, 18, 16, 16), true));
        await Assert.That(ModPreviewKey.ForMaterial("Wall", id, -1, -1, world)).IsEqualTo(new ModPreviewKey("Test", "Walls", "Stone", new PixelRect(44, 44, 16, 16), true));

        world.TileMap[0].ModName = "Other";
        world.TileMap[0].FrameImportant = true;
        await Assert.That(ModPreviewKey.ForMaterial("Tile", id, -1, -1, world)).IsEqualTo(new ModPreviewKey("Other", "Tiles", "CoralTile", new PixelRect(0, 0, 16, 16)));
        await Assert.That(tile!.Value.ModName).IsEqualTo("Test");
        world.VirtualTileIdToMapIndex[id] = -1;
        world.VirtualWallIdToMapIndex[id] = 1;
        await Assert.That(ModPreviewKey.ForMaterial("Tile", id, -1, -1, world)).IsNull();
        await Assert.That(ModPreviewKey.ForMaterial("Wall", id, -1, -1, world)).IsNull();
        await Assert.That(ModPreviewKey.ForMaterial("Tile", 65536 + id, -1, -1, world)).IsNull();
    }

    [Test]
    public async Task StylesUseOriginalFrameGeometryAndAssetNames()
    {
        var tile = new TileProperty
        {
            Id = WorldConfiguration.TileCount, Name = "Test:CoralTile", LocalizedName = "Corail",
            IsFramed = true, TextureGrid = new(16, 18), FrameGap = new(2, 1), FrameSize = [new(3, 4)],
            Frames = [new() { Name = "Red", UV = new(36, 19), Size = new(2, 3) }]
        };
        var expected = new ModPreviewKey("Test", "Tiles", "CoralTile", new PixelRect(36, 19, 34, 56));
        var browser = new SpriteBrowserViewModel([tile]) { Filter = "red" };
        var style = browser.Styles.ShouldHaveSingleItem();
        await Assert.That(ModPreviewKey.ForTile(browser.ModTile(style.Tile)!, style: style)).IsEqualTo(expected);
        await Assert.That(ModPreviewKey.ForTile(tile)).IsEqualTo(expected);
        await Assert.That(ModPreviewKey.ForTile(tile, 36, 19)).IsEqualTo(expected);
        await Assert.That(ModPreviewKey.ForSheet(tile)).IsEqualTo(new ModPreviewKey("Test", "Tiles", "CoralTile"));
        await Assert.That(expected.AllowOriginFallback).IsFalse();
    }

    [Test]
    public async Task VanillaNamesAndBrokenIdentitiesNeverSelectAnArchive()
    {
        await Assert.That(ModPreviewKey.ForItem(new Item { ModName = "Terraria", ModItemName = "Coral" })).IsNull();
        await Assert.That(ModPreviewKey.ForItem(new Item { ModName = "Test" })).IsNull();
        await Assert.That(ModPreviewKey.ForTile(new TileProperty { Id = 1, Name = "Test:Tile" })).IsNull();
        await Assert.That(ModPreviewKey.ForTile(new TileProperty { Id = WorldConfiguration.TileCount, Name = ":Tile" })).IsNull();
        await Assert.That(ModPreviewKey.ForWall(new WallProperty { Id = WorldConfiguration.WallCount, Name = "Test:" })).IsNull();
        await Assert.That(ModPreviewKey.ForMaterial("Npc", 30001, -1, -1, null)).IsNull();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task RecycledItemSlotHandlesDifferentModsWithNetIdZeroAndClear()
    {
        var slot = new TilePreview();
        var item = new Item { ModName = "Test", ModItemName = "Coral" };
        slot.SetItem(item);
        await Assert.That(slot.Kind).IsEqualTo("Item");
        await Assert.That(slot.Id).IsEqualTo(0);
        await Assert.That(slot.ResolveModKey()).IsEqualTo(new ModPreviewKey("Test", "Items", "Coral"));
        item.ModName = "Other";
        slot.SetItem(item);
        await Assert.That(slot.ResolveModKey()).IsEqualTo(new ModPreviewKey("Other", "Items", "Coral"));
        slot.SetItem(new Item());
        await Assert.That(slot.ResolveModKey()).IsNull();
        slot.SetItem(item);
        slot.SetItem(new Item { NetId = 1, ModName = "Unavailable", ModItemName = "Coral" });
        await Assert.That(slot.Id).IsEqualTo(0);
        await Assert.That(slot.ResolveModKey()!.Value.ModName).IsEqualTo("Unavailable");
        slot.Id = 1;
        await Assert.That(slot.ResolveModKey()).IsNull();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void SameSelectionRebindsBothPickersWhenTheWorldChanges()
    {
        const ushort id = 30001;
        var tools = new ToolSelectionViewModel([]);
        using var shell = new MainWindowViewModel(new DocumentService(), tools);
        DocumentViewModel Document(string name)
        {
            var world = new World(10, 10, name)
            {
                Tiles = new Tile[10, 10],
                TwldData = new()
                {
                    TileMap = [new() { ModName = name, Name = "CoralTile" }, new() { ModName = name, Name = "Door", FrameImportant = true }],
                    WallMap = [new() { ModName = name, Name = "Stone" }],
                    VirtualTileIdToMapIndex = { [id] = 0, [id + 1] = 1 },
                    VirtualWallIdToMapIndex = { [id] = 0 }
                }
            };
            return new DocumentViewModel(world, tools, tools.TilePicker);
        }
        shell.ReplaceDocument(Document("First"));
        var tile = new MaterialPicker { Kind = MaterialKind.Tile, SelectedId = id };
        var wall = new TabbedMaterialPicker { Kind = MaterialKind.WallMask, SelectedId = id };
        var owner = new Window { DataContext = shell, Content = new StackPanel { Children = { tile, wall } } };
        try
        {
            owner.Show();
            void Check(string name)
            {
                owner.UpdateLayout();
                var next = tile.GetVisualDescendants().OfType<TilePreview>().ShouldHaveSingleItem();
                next.ResolveModKey()!.Value.ModName.ShouldBe(name);
                tile.GetVisualDescendants().OfType<TextBlock>().ShouldContain(t => t.Text == name + ":CoralTile");
                var list = wall.GetVisualDescendants().OfType<ListBox>().ShouldHaveSingleItem();
                list.SelectedItem.ShouldBeOfType<MaterialChoice>().Name.ShouldBe(name + ":Stone");
                wall.SelectedId.ShouldBe(id);
                MaterialChoice.ActiveCatalog(MaterialKind.Tile, tile).Where(c => c.Id >= id).ShouldHaveSingleItem();
                MaterialChoice.ActiveCatalog(MaterialKind.Exclusion, tile).Count(c => c.Id >= id).ShouldBe(2);
            }
            Check("First");
            shell.ReplaceDocument(Document("Second"));
            Check("Second");
        }
        finally { owner.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task BrowserAllowsModThumbnailsIndependentlyOfVanillaContent()
    {
        var tile = new TileProperty { Id = WorldConfiguration.TileCount, Name = "Test:CoralTile", IsFramed = true };
        var vm = new SpriteBrowserViewModel([tile]);
        await Assert.That(new SpriteBrowser { DataContext = vm }.HasThumbnails).IsTrue();
        await Assert.That(new SpriteBrowser(null) { DataContext = vm }.HasThumbnails).IsFalse();
    }
}
