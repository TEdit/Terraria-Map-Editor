using TEdit.Editor.Edits;
using TEdit.Editor.Search;
using TUnit.Assertions.Enums;
using TEdit.Configuration;
using TEdit.Terraria;
using TEdit.Terraria.Player;
using TEdit5.ViewModels.Inspect;
using TEdit5.ViewModels.Player;
using TEdit5.Views.Tools;

namespace TEdit5.Tests.ContentVersion;

public sealed partial class ContentVersionTests
{
    [Test, TestExecutor<HeadlessExecutor>]
    public async Task MaterialsRespectReleaseLimitsWithoutChangingTheCatalog()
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
            await Assert.That(all).Contains(id => id > max && id <= vanilla);
            await Assert.That(MaterialChoice.VisibleCatalog(kind).Select(c => c.Id)).IsEquivalentTo(all.Where(id => id <= max || id > vanilla), CollectionOrdering.Matching);
        }
        var boulder = WorldConfiguration.PlatformProperties.Single(f => f.Name == "Boulder Platform");
        await Assert.That(MaterialChoice.VisibleCatalog(MaterialKind.Platform)).DoesNotContain(item => item.Id == boulder.Id);
        await Assert.That(MaterialChoice.VisibleCatalog(MaterialKind.Paint)).IsEquivalentTo(MaterialChoice.Catalog(MaterialKind.Paint), CollectionOrdering.Matching);
        await Assert.That(ContentVersionFilter.IsItemAllowed(-15)).IsTrue();
        await Assert.That(ContentVersionFilter.IsItemAllowed(latest.MaxItemId + 1)).IsTrue();
        shell.SpecificContentVersion = "Latest";
        await Assert.That(MaterialChoice.VisibleCatalog(MaterialKind.Platform)).Contains(item => item.Id == boulder.Id);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task NewDoorAndBannerDisappearFromSearchWithoutRemovingScriptingStyles()
    {
        using var shell = Shell();
        var doc = Install(shell);
        var sprites = doc.Inspection.GetSprites(doc);
        var door = WorldConfiguration.TileProperties[10].Frames!.First(f => f.Name == "Aetherium Door").UV;
        var wood = WorldConfiguration.TileProperties[10].Frames!.First(f => f.Name == "Wooden Door").UV;
        var banner = WorldConfiguration.TileProperties[91].Frames!.Single(f => f.Variety == "Water Bolt Mimic Banner").UV;
        sprites.Filter = "Aetherium";
        await Assert.That(sprites.Sheets).Contains(s => s.Tile == 10);
        await Assert.That(sprites.Styles).Contains(s => s.Tile == 10 && s.UV == door);
        shell.SpecificContentVersion = "1.4.4.9";
        await Assert.That(sprites.Sheets).DoesNotContain(s => s.Tile == 10);
        await Assert.That(sprites.Styles).DoesNotContain(s => s.Tile == 10 && s.UV == door);
        await Assert.That(sprites.AllSheets.Single(s => s.Tile == 10).Styles).Contains(s => s.UV == door);
        sprites.Filter = "10";
        await Assert.That(sprites.Styles).Contains(s => s.Tile == 10 && s.UV == wood);
        await Assert.That(sprites.Styles).DoesNotContain(s => s.Tile == 10 && s.UV == door);
        sprites.Filter = "91";
        await Assert.That(sprites.Styles).DoesNotContain(s => s.Tile == 91 && s.UV == banner);
        sprites.Filter = "26";
        await Assert.That(sprites.Styles).Contains(s => s.Tile == 26 && s.Name.Contains("Demon Altar"));
        shell.SpecificContentVersion = "Latest";
        sprites.Filter = "Aetherium";
        await Assert.That(sprites.Styles).Contains(s => s.Tile == 10 && s.UV == door);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments(false)]
    [Arguments(true)]
    public async Task FindAndFilterPruneHiddenChecksEvenOnInactiveTabs(bool filter)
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
        await Assert.That(query.Rows).Contains(r => r.IsChecked);
        shell.SpecificContentVersion = "1.4.4.9";
        await Assert.That(query.Rows).DoesNotContain(r => r.Choice.Id == 10 && r.Choice.UV == door);
        await Assert.That(query.Count).IsEqualTo(filter ? 4 : 3);
        query.Search = "";
        await Assert.That(query.Rows).Contains(r => r.Choice.Id == 10 && r.Choice.UV == null && r.IsChecked);
        doc.World.Tiles[0, 0].Wall = 346;
        doc.World.Tiles[1, 0].Wall = 347;
        var snapshot = query.Snapshot();
        await Assert.That(snapshot.Matches(doc.World, 0, 0)).IsTrue();
        await Assert.That(snapshot.Matches(doc.World, 1, 0)).IsFalse();
        if (filter)
        {
            await Assert.That(doc.Inspection.IsFilterEnabled).IsTrue();
            await Assert.That(doc.Inspection.Filter!.Query.Matches(doc.World, 0, 0)).IsTrue();
            await Assert.That(doc.Inspection.Filter.Query.Matches(doc.World, 1, 0)).IsFalse();
        }
        else
        {
            await Assert.That(doc.Inspection.Results.Rows).IsEmpty();
            await Assert.That(doc.Inspection.CurrentResult).IsNull();
        }
        shell.SpecificContentVersion = "Latest";
        query.Tab = filter ? 1 : 2;
        await Assert.That(query.Rows.Single(r => r.Choice.Id == 347).IsChecked).IsFalse();
        await Assert.That(query.Rows.Single(r => r.Choice.Id == 346).IsChecked).IsTrue();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task TruncatedSearchTotalExpiresOnVersionChangeEvenIfTheVisibleRowIsAllowed()
    {
        using var shell = Shell();
        var state = Install(shell).Inspection;
        var result = new WorldMatch("Stone", "Tile", 10, 20, null) { Choice = new(QueryCategory.Tiles, 1, "Stone") };
        state.Results = new([result], 1001);
        state.CurrentResult = result;
        shell.RefreshContentVersion();
        await Assert.That(state.Results.Total).IsEqualTo(1001);
        await Assert.That(state.CurrentResult).IsSameReferenceAs(result);
        shell.SpecificContentVersion = "1.4.4.9";
        await Assert.That(state.Results.Total).IsEqualTo(0);
        await Assert.That(state.CurrentResult).IsNull();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task WholeSheetSearchAndAppliedFilterRespectHiddenStylesWithoutChangingEarlierSnapshots()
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
        await Assert.That(latest.Matches(world, 20, 10)).IsTrue();
        await Assert.That(limited.Matches(world, 10, 10)).IsTrue();
        await Assert.That(limited.Matches(world, 20, 10)).IsFalse();
        await Assert.That(picker.Snapshot().Matches(world, 20, 11)).IsFalse();
        shell.SpecificContentVersion = "Latest";
        await Assert.That(doc.Inspection.Filter!.Query.Matches(world, 20, 10)).IsTrue();
        await Assert.That(limited.Matches(world, 20, 10)).IsFalse();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task HiddenPlayerAndChestItemsStayIntactWhenTheirChoicesAreFiltered()
    {
        using var shell = Shell();
        Install(shell);
        var path = FileName("synthetic.plr");
        var player = new PlayerCharacter { Name = "Inventory" };
        player.Inventory[0] = new PlayerItem(5456, 1);
        PlayerFile.Save(path, player);
        var editor = PlayerEditorViewModel.Load(path);
        var restricted = WorldConfiguration.ItemProperties.Where(i => i.Id is 5455 or 5456).ToDictionary(i => i.Id);
        var slot = new SlotDraft("Chest", new Item(1, 5456), _ => throw new InvalidOperationException("Unexpected edit"), restricted);
        await Assert.That(editor.Inventory.Choices).Contains(i => i.Id == 5456);
        var helmets = editor.Equipment.Choices;
        var dyes = editor.Equipment.DyeChoices;
        shell.SpecificContentVersion = "1.4.4.9";
        await Assert.That(editor.Equipment.Choices).IsEquivalentTo(helmets.Where(i => i.Id <= 5455), CollectionOrdering.Matching);
        await Assert.That(editor.Equipment.DyeChoices).IsEquivalentTo(dyes.Where(i => i.Id <= 5455), CollectionOrdering.Matching);
        await Assert.That(editor.Inventory.Choices).Contains(i => i.Id == 5455);
        await Assert.That(editor.Inventory.Choices).DoesNotContain(i => i.Id == 5456);
        await Assert.That(slot.VisibleChoices(false).ShouldHaveSingleItem().Id).IsEqualTo(5455);
        await Assert.That(slot.VisibleChoices(true)).DoesNotContain(i => i.Id == 5456);
        await Assert.That(editor.Inventory.Slots[0].Item.NetId).IsEqualTo(5456);
        await Assert.That(slot.Item.NetId).IsEqualTo(5456);
        await Assert.That(editor.IsModified).IsFalse();
        await Assert.That(slot.Edited).IsFalse();
        shell.SpecificContentVersion = "Latest";
        await Assert.That(slot.VisibleChoices(false)).Contains(i => i.Id == 5456);
    }
}
