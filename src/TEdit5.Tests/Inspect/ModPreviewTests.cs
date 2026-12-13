using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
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
    [Fact]
    public void SharedVirtualIdsAreScopedToTheirWorldAndCategory()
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
        Assert.Equal(new ModPreviewKey("Test", "Tiles", "CoralTile", new PixelRect(18, 18, 16, 16), true), tile);
        Assert.Equal(new ModPreviewKey("Test", "Walls", "Stone", new PixelRect(44, 44, 16, 16), true),
            ModPreviewKey.ForMaterial("Wall", id, -1, -1, world));

        world.TileMap[0].ModName = "Other";
        world.TileMap[0].FrameImportant = true;
        Assert.Equal(new ModPreviewKey("Other", "Tiles", "CoralTile", new PixelRect(0, 0, 16, 16)),
            ModPreviewKey.ForMaterial("Tile", id, -1, -1, world));
        Assert.Equal("Test", tile!.Value.ModName);
        world.VirtualTileIdToMapIndex[id] = -1;
        world.VirtualWallIdToMapIndex[id] = 1;
        Assert.Null(ModPreviewKey.ForMaterial("Tile", id, -1, -1, world));
        Assert.Null(ModPreviewKey.ForMaterial("Wall", id, -1, -1, world));
        Assert.Null(ModPreviewKey.ForMaterial("Tile", 65536 + id, -1, -1, world));
    }

    [Fact]
    public void StylesUseOriginalFrameGeometryAndAssetNames()
    {
        var tile = new TileProperty
        {
            Id = WorldConfiguration.TileCount, Name = "Test:CoralTile", LocalizedName = "Corail",
            IsFramed = true, TextureGrid = new(16, 18), FrameGap = new(2, 1), FrameSize = [new(3, 4)],
            Frames = [new() { Name = "Red", UV = new(36, 19), Size = new(2, 3) }]
        };
        var expected = new ModPreviewKey("Test", "Tiles", "CoralTile", new PixelRect(36, 19, 34, 56));
        var browser = new SpriteBrowserViewModel([tile]) { Filter = "red" };
        var style = Assert.Single(browser.Styles);
        Assert.Equal(expected, ModPreviewKey.ForTile(browser.ModTile(style.Tile)!, style: style));
        Assert.Equal(expected, ModPreviewKey.ForTile(tile));
        Assert.Equal(expected, ModPreviewKey.ForTile(tile, 36, 19));
        Assert.Equal(new ModPreviewKey("Test", "Tiles", "CoralTile"), ModPreviewKey.ForSheet(tile));
        Assert.False(expected.AllowOriginFallback);
    }

    [Fact]
    public void VanillaNamesAndBrokenIdentitiesNeverSelectAnArchive()
    {
        Assert.Null(ModPreviewKey.ForItem(new Item { ModName = "Terraria", ModItemName = "Coral" }));
        Assert.Null(ModPreviewKey.ForItem(new Item { ModName = "Test" }));
        Assert.Null(ModPreviewKey.ForTile(new TileProperty { Id = 1, Name = "Test:Tile" }));
        Assert.Null(ModPreviewKey.ForTile(new TileProperty { Id = WorldConfiguration.TileCount, Name = ":Tile" }));
        Assert.Null(ModPreviewKey.ForWall(new WallProperty { Id = WorldConfiguration.WallCount, Name = "Test:" }));
        Assert.Null(ModPreviewKey.ForMaterial("Npc", 30001, -1, -1, null));
    }

    [AvaloniaFact]
    public void RecycledItemSlotHandlesDifferentModsWithNetIdZeroAndClear()
    {
        var slot = new TilePreview();
        var item = new Item { ModName = "Test", ModItemName = "Coral" };
        slot.SetItem(item);
        Assert.Equal("Item", slot.Kind);
        Assert.Equal(0, slot.Id);
        Assert.Equal(new ModPreviewKey("Test", "Items", "Coral"), slot.ResolveModKey());
        item.ModName = "Other";
        slot.SetItem(item);
        Assert.Equal(new ModPreviewKey("Other", "Items", "Coral"), slot.ResolveModKey());
        slot.SetItem(new Item());
        Assert.Null(slot.ResolveModKey());
        slot.SetItem(item);
        slot.SetItem(new Item { NetId = 1, ModName = "Unavailable", ModItemName = "Coral" });
        Assert.Equal(0, slot.Id);
        Assert.Equal("Unavailable", slot.ResolveModKey()!.Value.ModName);
        slot.Id = 1;
        Assert.Null(slot.ResolveModKey());
    }

    [AvaloniaFact]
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
                var next = Assert.Single(tile.GetVisualDescendants().OfType<TilePreview>());
                Assert.Equal(name, next.ResolveModKey()!.Value.ModName);
                Assert.Contains(tile.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == name + ":CoralTile");
                var list = Assert.Single(wall.GetVisualDescendants().OfType<ListBox>());
                Assert.Equal(name + ":Stone", Assert.IsType<MaterialChoice>(list.SelectedItem).Name);
                Assert.Equal(id, wall.SelectedId);
                Assert.Single(MaterialChoice.ActiveCatalog(MaterialKind.Tile, tile), c => c.Id >= id);
                Assert.Equal(2, MaterialChoice.ActiveCatalog(MaterialKind.Exclusion, tile).Count(c => c.Id >= id));
            }
            Check("First");
            shell.ReplaceDocument(Document("Second"));
            Check("Second");
        }
        finally { owner.Close(); }
    }

    [AvaloniaFact]
    public void BrowserAllowsModThumbnailsIndependentlyOfVanillaContent()
    {
        var tile = new TileProperty { Id = WorldConfiguration.TileCount, Name = "Test:CoralTile", IsFramed = true };
        var vm = new SpriteBrowserViewModel([tile]);
        Assert.True(new SpriteBrowser { DataContext = vm }.HasThumbnails);
        Assert.False(new SpriteBrowser(null) { DataContext = vm }.HasThumbnails);
    }
}
