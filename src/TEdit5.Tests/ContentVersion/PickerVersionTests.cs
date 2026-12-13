using Avalonia.Headless.XUnit;
using TEdit.Configuration;
using TEdit.Terraria;
using TEdit.Terraria.Player;
using TEdit5.ViewModels.Inspect;
using TEdit5.ViewModels.Player;
using TEdit5.Views.Tools;

namespace TEdit5.Tests.ContentVersion;

public sealed partial class ContentVersionTests
{
    [AvaloniaFact]
    public void MaterialsRespectReleaseLimitsWithoutChangingTheCatalog()
    {
        using var shell = Shell();
        Install(shell);
        shell.SpecificContentVersion = "1.4.4.9";
        var latest = WorldConfiguration.SaveConfiguration.GetData(WorldConfiguration.SaveConfiguration.GetMaxVersion());
        foreach (var kind in new[] { MaterialKind.Tile, MaterialKind.TileMask, MaterialKind.Exclusion, MaterialKind.Wall, MaterialKind.WallMask })
        {
            bool wall = kind is MaterialKind.Wall or MaterialKind.WallMask;
            int max = wall ? 346 : 692;
            int vanilla = wall ? latest.MaxWallId : latest.MaxTileId;
            var all = MaterialChoice.Catalog(kind).Select(c => c.Id).ToArray();
            Assert.Contains(all, id => id > max && id <= vanilla);
            Assert.Equal(all.Where(id => id <= max || id > vanilla), MaterialChoice.VisibleCatalog(kind).Select(c => c.Id));
        }
        var boulder = WorldConfiguration.PlatformProperties.Single(f => f.Name == "Boulder Platform");
        Assert.DoesNotContain(MaterialChoice.VisibleCatalog(MaterialKind.Platform), item => item.Id == boulder.Id);
        Assert.Equal(MaterialChoice.Catalog(MaterialKind.Paint), MaterialChoice.VisibleCatalog(MaterialKind.Paint));
        Assert.True(ContentVersionFilter.IsItemAllowed(-15));
        Assert.True(ContentVersionFilter.IsItemAllowed(latest.MaxItemId + 1));
        shell.SpecificContentVersion = "Latest";
        Assert.Contains(MaterialChoice.VisibleCatalog(MaterialKind.Platform), item => item.Id == boulder.Id);
    }

    [AvaloniaFact]
    public void NewDoorAndBannerDisappearFromSearchWithoutRemovingScriptingStyles()
    {
        using var shell = Shell();
        var doc = Install(shell);
        var sprites = doc.Inspection.GetSprites(doc);
        var door = WorldConfiguration.TileProperties[10].Frames!.First(f => f.Name == "Aetherium Door").UV;
        var wood = WorldConfiguration.TileProperties[10].Frames!.First(f => f.Name == "Wooden Door").UV;
        var banner = WorldConfiguration.TileProperties[91].Frames!.Single(f => f.Variety == "Water Bolt Mimic Banner").UV;
        sprites.Filter = "Aetherium";
        Assert.Contains(sprites.Sheets, s => s.Tile == 10);
        Assert.Contains(sprites.Styles, s => s.Tile == 10 && s.UV == door);
        shell.SpecificContentVersion = "1.4.4.9";
        Assert.DoesNotContain(sprites.Sheets, s => s.Tile == 10);
        Assert.DoesNotContain(sprites.Styles, s => s.Tile == 10 && s.UV == door);
        Assert.Contains(sprites.AllSheets.Single(s => s.Tile == 10).Styles, s => s.UV == door);
        sprites.Filter = "10";
        Assert.Contains(sprites.Styles, s => s.Tile == 10 && s.UV == wood);
        Assert.DoesNotContain(sprites.Styles, s => s.Tile == 10 && s.UV == door);
        sprites.Filter = "91";
        Assert.DoesNotContain(sprites.Styles, s => s.Tile == 91 && s.UV == banner);
        sprites.Filter = "26";
        Assert.Contains(sprites.Styles, s => s.Tile == 26 && s.Name.Contains("Demon Altar"));
        shell.SpecificContentVersion = "Latest";
        sprites.Filter = "Aetherium";
        Assert.Contains(sprites.Styles, s => s.Tile == 10 && s.UV == door);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void FindAndFilterPruneHiddenChecksEvenOnInactiveTabs(bool filter)
    {
        using var shell = Shell();
        var doc = Install(shell);
        var query = filter ? doc.Inspection.FilterPicker : doc.Inspection.FindPicker;
        if (!filter)
        {
            query.Rows.Single(r => r.Choice.Id == 5455).IsChecked = true;
            query.Rows.Single(r => r.Choice.Id == 5456).IsChecked = true;
        }
        query.Tab = filter ? 1 : 2;
        query.Rows.Single(r => r.Choice.Id == 346).IsChecked = true;
        var hiddenWall = query.Rows.Single(r => r.Choice.Id == 347);
        hiddenWall.IsChecked = true;
        if (filter)
        {
            doc.Inspection.Filter = new(query.Snapshot(), false, 0, 0, FilterBackground.Normal, 0, true);
            doc.Inspection.IsFilterEnabled = true;
            query.Tab = 2;
            query.Rows.First().IsChecked = true;
            query.Tab = 3;
            query.Rows.First().IsChecked = true;
        }
        else
        {
            var result = new WorldMatch("Wall", "Wall", 1, 0, null) { Choice = hiddenWall.Choice };
            doc.Inspection.Results = new([result], 1);
            doc.Inspection.CurrentResult = result;
        }
        query.Tab = query.Tabs.Length - 1;
        var door = WorldConfiguration.TileProperties[10].Frames!.First(f => f.Name == "Aetherium Door").UV;
        query.Rows.Single(r => r.Choice.Id == 10 && r.Choice.UV == door).IsChecked = true;
        query.Rows.Single(r => r.Choice.Id == 10 && r.Choice.UV == null).IsChecked = true;
        query.Search = "Aetherium";
        Assert.Contains(query.Rows, r => r.IsChecked);
        shell.SpecificContentVersion = "1.4.4.9";
        Assert.DoesNotContain(query.Rows, r => r.Choice.Id == 10 && r.Choice.UV == door);
        Assert.Equal(filter ? 4 : 3, query.Count);
        query.Search = "";
        Assert.Contains(query.Rows, r => r.Choice.Id == 10 && r.Choice.UV == null && r.IsChecked);
        doc.World.Tiles[0, 0].Wall = 346;
        doc.World.Tiles[1, 0].Wall = 347;
        var snapshot = query.Snapshot();
        Assert.True(snapshot.Matches(doc.World, 0, 0));
        Assert.False(snapshot.Matches(doc.World, 1, 0));
        if (filter)
        {
            Assert.True(doc.Inspection.IsFilterEnabled);
            Assert.True(doc.Inspection.Filter!.Query.Matches(doc.World, 0, 0));
            Assert.False(doc.Inspection.Filter.Query.Matches(doc.World, 1, 0));
        }
        else
        {
            Assert.Empty(doc.Inspection.Results.Rows);
            Assert.Null(doc.Inspection.CurrentResult);
        }
        shell.SpecificContentVersion = "Latest";
        query.Tab = filter ? 1 : 2;
        Assert.False(query.Rows.Single(r => r.Choice.Id == 347).IsChecked);
        Assert.True(query.Rows.Single(r => r.Choice.Id == 346).IsChecked);
    }

    [AvaloniaFact]
    public void TruncatedSearchTotalExpiresOnVersionChangeEvenIfTheVisibleRowIsAllowed()
    {
        using var shell = Shell();
        var state = Install(shell).Inspection;
        var result = new WorldMatch("Stone", "Tile", 10, 20, null) { Choice = new(QueryCategory.Tiles, 1, "Stone") };
        state.Results = new([result], 1001);
        state.CurrentResult = result;
        shell.RefreshContentVersion();
        Assert.Equal(1001, state.Results.Total);
        Assert.Same(result, state.CurrentResult);
        shell.SpecificContentVersion = "1.4.4.9";
        Assert.Equal(0, state.Results.Total);
        Assert.Null(state.CurrentResult);
    }

    [AvaloniaFact]
    public void WholeSheetSearchAndAppliedFilterRespectHiddenStylesWithoutChangingEarlierSnapshots()
    {
        using var shell = Shell();
        var doc = Install(shell);
        var world = doc.World;
        var frames = WorldConfiguration.TileProperties[10].Frames!;
        void PutDoor(int x, string name)
        {
            var uv = frames.First(f => f.Name == name).UV;
            for (int y = 0; y < 3; y++)
                world.Tiles[x, 10 + y] = new Tile { IsActive = true, Type = 10, U = uv.X, V = (short)(uv.Y + y * 18) };
        }
        PutDoor(10, "Wooden Door");
        PutDoor(20, "Aetherium Door");
        var picker = doc.Inspection.FilterPicker;
        picker.Tab = picker.Tabs.Length - 1;
        picker.Rows.Single(r => r.Choice.Id == 10 && r.Choice.UV == null).IsChecked = true;
        var latest = picker.Snapshot();
        doc.Inspection.Filter = new(latest, false, 0, 0, FilterBackground.Normal, 0, true);
        doc.Inspection.IsFilterEnabled = true;
        shell.SpecificContentVersion = "1.4.4.9";
        var limited = doc.Inspection.Filter!.Query;
        Assert.True(latest.Matches(world, 20, 10));
        Assert.True(limited.Matches(world, 10, 10));
        Assert.False(limited.Matches(world, 20, 10));
        Assert.False(picker.Snapshot().Matches(world, 20, 11));
        shell.SpecificContentVersion = "Latest";
        Assert.True(doc.Inspection.Filter!.Query.Matches(world, 20, 10));
        Assert.False(limited.Matches(world, 20, 10));
    }

    [AvaloniaFact]
    public void HiddenPlayerAndChestItemsStayIntactWhenTheirChoicesAreFiltered()
    {
        using var shell = Shell();
        Install(shell);
        var path = FileName("synthetic.plr");
        var player = new PlayerCharacter { Name = "Inventory" };
        player.Inventory[0] = new PlayerItem(5456, 1);
        PlayerFile.Save(path, player);
        var editor = PlayerEditorViewModel.Load(path);
        var restricted = WorldConfiguration.ItemProperties.Where(i => i.Id is 5455 or 5456).ToDictionary(i => i.Id);
        var slot = new SlotDraft("Chest", new Item(1, 5456), _ => Assert.Fail("Unexpected edit"), restricted);
        Assert.Contains(editor.Inventory.Choices, i => i.Id == 5456);
        var helmets = editor.Equipment.Choices;
        var dyes = editor.Equipment.DyeChoices;
        shell.SpecificContentVersion = "1.4.4.9";
        Assert.Equal(helmets.Where(i => i.Id <= 5455), editor.Equipment.Choices);
        Assert.Equal(dyes.Where(i => i.Id <= 5455), editor.Equipment.DyeChoices);
        Assert.Contains(editor.Inventory.Choices, i => i.Id == 5455);
        Assert.DoesNotContain(editor.Inventory.Choices, i => i.Id == 5456);
        Assert.Equal(5455, Assert.Single(slot.VisibleChoices(false)).Id);
        Assert.DoesNotContain(slot.VisibleChoices(true), i => i.Id == 5456);
        Assert.Equal(5456, editor.Inventory.Slots[0].Item.NetId);
        Assert.Equal(5456, slot.Item.NetId);
        Assert.False(editor.IsModified);
        Assert.False(slot.Edited);
        shell.SpecificContentVersion = "Latest";
        Assert.Contains(slot.VisibleChoices(false), i => i.Id == 5456);
    }
}
