using TEdit.Editor.Edits;
using TUnit.Assertions.Enums;
using System.IO.Compression;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using TEdit.Common.IO;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit.Terraria.TModLoader;
using TEdit.ViewModel;
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Inspect;
using TEdit5.Views.Inspect;

namespace TEdit5.Tests.Inspect;

public class ModdedWorldRoundTripTests
{
    private static string Fixture(string name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "WorldFiles", name);
        if (new FileInfo(path).Length < 200 && File.ReadAllText(path).StartsWith("version ", StringComparison.Ordinal))
            throw new InvalidDataException($"Missing Git LFS content for {name}. Run git lfs pull --include=\"src/TEdit.Tests/WorldFiles/CalamitySmall.*\".");
        return path;
    }

    private static TagCompound CalamityState(TwldData data) => data.RawTag.GetList<TagCompound>("modData")
        .Single(record => record.GetString("mod") == "CalamityMod" && record.GetString("name") == "MiscWorldStateSystem")
        .GetCompound("data");

    private static (short X, short Y, string Mod, string Name)[] EntityIdentities(TwldData data) =>
        data.ModTileEntities.Select(tag => (tag.GetShort("X"), tag.GetShort("Y"), tag.GetString("mod"), tag.GetString("name")))
            .Order().ToArray();

    private static void ApplyNbtEdit(DocumentViewModel document, Chest chest)
    {
        document.Inspection.PendingNbtTarget = ObjectTarget.From(chest);
        var explorer = new NbtExplorer { Document = document };
        var window = new Window { Width = 360, Height = 610, Content = explorer };
        try
        {
            window.Show();
            window.UpdateLayout();
            var tree = explorer.FindControl<TreeView>("Tree")!;
            var selected = tree.SelectedItem.ShouldBeOfType<NbtNodeViewModel>();
            selected.EntityKind.ShouldBe(NbtEntityKind.Chest);
            explorer.FindControl<Button>("Open")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            document.Inspection.SelectedObject.ShouldBeSameAs(chest);

            var mods = tree.Items.OfType<NbtNodeViewModel>().Single(node => node.Name == "modData");
            mods.IsExpanded = true;
            var system = mods.Children.Single(node => node.RawValue is TagCompound tag &&
                tag.GetString("name") == "MiscWorldStateSystem");
            system.IsExpanded = true;
            var data = system.Children.Single(node => node.Name == "data");
            data.IsExpanded = true;
            tree.SelectedItem = data.Children.Single(node => node.Name == "Reforges");
            var value = explorer.FindControl<TextBox>("Value")!;
            value.Text.ShouldBe("0");
            value.Text = "1";
            explorer.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, Language.common_apply))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            document.IsModified.ShouldBeTrue();
            CalamityState(document.World.TwldData).GetInt("Reforges").ShouldBe(1);
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task CalamityChestAndNbtEditsSurviveSavingANewWorldPair()
    {
        var folder = Directory.CreateTempSubdirectory("TEdit5-Calamity-");
        try
        {
            string PathTo(string name) => Path.Combine(folder.FullName, name);
            var input = PathTo("source.wld");
            var output = PathTo("renamed.wld");
            using (var archive = ZipFile.OpenRead(Fixture("CalamitySmall.wld.zip")))
            {
                var entry = archive.Entries.ShouldHaveSingleItem();
                await Assert.That(entry.FullName).IsEqualTo("CalamitySmall.wld");
                entry.ExtractToFile(input);
            }
            File.Copy(Fixture("CalamitySmall.twld"), PathTo("source.twld"));
            var original = File.ReadAllBytes(input);
            var sidecar = File.ReadAllBytes(PathTo("source.twld"));
            var service = new DocumentService(new EditorPreferences(), PathTo("autosaves"), backups: null);
            await Assert.That((await World.ValidateWorldFileAsync(input)).IsTModLoader).IsTrue();
            var world = await service.OpenAsync(input, null!);
            var tools = new ToolSelectionViewModel([]);
            using var document = new DocumentViewModel(world, tools, tools.TilePicker) { FilePath = input };
            var before = world.TwldData.ShouldBeOfType<TwldData>();
            var identity = (world.WorldGUID, world.WorldId, world.TilesWide, world.TilesHigh);
            var names = before.TileMap.Select(t => t.FullName).ToArray();
            var walls = before.WallMap.Select(w => w.FullName).ToArray();
            var tiles = before.ModTileGrid.ToArray();
            var wallCells = before.ModWallGrid.ToArray();
            var entities = EntityIdentities(before);
            var chests = before.ModChestItems.Count;
            var mods = before.Header.GetList<string>("usedMods").ToArray();
            await Assert.That(tiles).IsNotEmpty();
            await Assert.That(wallCells).IsNotEmpty();
            await Assert.That(entities).IsNotEmpty();
            await Assert.That(mods).Contains("CalamityMod");
            var chest = world.Chests.Single(c => c.X == 347 && c.Y == 626);
            await Assert.That(chest.Items[1].ModItemName).IsEqualTo("EnchantedKnifeStaff");
            ApplyNbtEdit(document, chest);
            var edit = new ObjectDraft(world, ObjectTarget.From(chest)) { Text = "Calamity chest" };
            await Assert.That(edit.Commit(document.Session)).IsTrue();
            await service.SaveAsync(document, output, null!);
            await Assert.That(document.IsModified).IsFalse();
            await Assert.That(document.FilePath).IsEqualTo(output);
            await Assert.That(File.Exists(PathTo("renamed.twld"))).IsTrue();
            await Assert.That(File.ReadAllBytes(input).AsSpan().SequenceEqual(original)).IsTrue();
            await Assert.That(File.ReadAllBytes(PathTo("source.twld")).AsSpan().SequenceEqual(sidecar)).IsTrue();

            var reopened = await service.OpenAsync(output, null!);
            var after = reopened.TwldData.ShouldBeOfType<TwldData>();
            await Assert.That(reopened.IsTModLoader).IsTrue();
            await Assert.That((reopened.WorldGUID, reopened.WorldId, reopened.TilesWide, reopened.TilesHigh)).IsEqualTo(identity);
            await Assert.That(CalamityState(after).GetInt("Reforges")).IsEqualTo(1);
            await Assert.That(after.TileMap.Select(t => t.FullName)).IsEquivalentTo(names, CollectionOrdering.Matching);
            await Assert.That(after.WallMap.Select(w => w.FullName)).IsEquivalentTo(walls, CollectionOrdering.Matching);
            await Assert.That(EntityIdentities(after)).IsEquivalentTo(entities, CollectionOrdering.Matching);
            await Assert.That(after.ModChestItems.Count).IsEqualTo(chests);
            await Assert.That(after.Header.GetList<string>("usedMods")).IsEquivalentTo(mods, CollectionOrdering.Matching);
            await Assert.That(after.ModTileGrid.Count).IsEqualTo(tiles.Length);
            await Assert.That(after.ModWallGrid.Count).IsEqualTo(wallCells.Length);
            foreach (var (position, tile) in tiles) await Assert.That(after.ModTileGrid[position]).IsEqualTo(tile);
            foreach (var (position, wall) in wallCells) await Assert.That(after.ModWallGrid[position]).IsEqualTo(wall);
            var restored = reopened.Chests.Single(c => c.X == 347 && c.Y == 626);
            await Assert.That(restored.Name).IsEqualTo("Calamity chest");
            await Assert.That(restored.Items[1].ModName).IsEqualTo("CalamityMod");
            await Assert.That(restored.Items[1].ModItemName).IsEqualTo("EnchantedKnifeStaff");
            await Assert.That(restored.Items[1].Prefix).IsEqualTo(34);
            await Assert.That(restored.Items[1].ModGlobalData.ShouldHaveSingleItem().GetString("name")).IsEqualTo("CalamityGlobalItem");
        }
        finally { folder.Delete(recursive: true); }
    }
}
