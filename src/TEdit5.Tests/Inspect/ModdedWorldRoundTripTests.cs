using System.IO.Compression;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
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
            var selected = Assert.IsType<NbtNodeViewModel>(tree.SelectedItem);
            Assert.Equal(NbtEntityKind.Chest, selected.EntityKind);
            explorer.FindControl<Button>("Open")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Same(chest, document.Inspection.SelectedObject);

            var mods = tree.Items.OfType<NbtNodeViewModel>().Single(node => node.Name == "modData");
            mods.IsExpanded = true;
            var system = mods.Children.Single(node => node.RawValue is TagCompound tag &&
                tag.GetString("name") == "MiscWorldStateSystem");
            system.IsExpanded = true;
            var data = system.Children.Single(node => node.Name == "data");
            data.IsExpanded = true;
            tree.SelectedItem = data.Children.Single(node => node.Name == "Reforges");
            var value = explorer.FindControl<TextBox>("Value")!;
            Assert.Equal("0", value.Text);
            value.Text = "1";
            explorer.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, Language.common_apply))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(document.IsModified);
            Assert.Equal(1, CalamityState(document.World.TwldData).GetInt("Reforges"));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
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
                var entry = Assert.Single(archive.Entries);
                Assert.Equal("CalamitySmall.wld", entry.FullName);
                entry.ExtractToFile(input);
            }
            File.Copy(Fixture("CalamitySmall.twld"), PathTo("source.twld"));
            var original = File.ReadAllBytes(input);
            var sidecar = File.ReadAllBytes(PathTo("source.twld"));
            var service = new DocumentService(new EditorPreferences(), PathTo("autosaves"), backups: null);
            Assert.True((await World.ValidateWorldFileAsync(input)).IsTModLoader);
            var world = await service.OpenAsync(input, null!);
            var tools = new ToolSelectionViewModel([]);
            using var document = new DocumentViewModel(world, tools, tools.TilePicker) { FilePath = input };
            var before = Assert.IsType<TwldData>(world.TwldData);
            var identity = (world.WorldGUID, world.WorldId, world.TilesWide, world.TilesHigh);
            var names = before.TileMap.Select(t => t.FullName).ToArray();
            var walls = before.WallMap.Select(w => w.FullName).ToArray();
            var tiles = before.ModTileGrid.ToArray();
            var wallCells = before.ModWallGrid.ToArray();
            var entities = EntityIdentities(before);
            var chests = before.ModChestItems.Count;
            var mods = before.Header.GetList<string>("usedMods").ToArray();
            Assert.NotEmpty(tiles);
            Assert.NotEmpty(wallCells);
            Assert.NotEmpty(entities);
            Assert.Contains("CalamityMod", mods);
            var chest = world.Chests.Single(c => c.X == 347 && c.Y == 626);
            Assert.Equal("EnchantedKnifeStaff", chest.Items[1].ModItemName);
            ApplyNbtEdit(document, chest);
            var edit = new ObjectDraft(world, ObjectTarget.From(chest)) { Text = "Calamity chest" };
            Assert.True(edit.Save(world));
            await service.SaveAsync(document, output, null!);
            Assert.False(document.IsModified);
            Assert.Equal(output, document.FilePath);
            Assert.True(File.Exists(PathTo("renamed.twld")));
            Assert.Equal(original, File.ReadAllBytes(input));
            Assert.Equal(sidecar, File.ReadAllBytes(PathTo("source.twld")));

            var reopened = await service.OpenAsync(output, null!);
            var after = Assert.IsType<TwldData>(reopened.TwldData);
            Assert.True(reopened.IsTModLoader);
            Assert.Equal(identity, (reopened.WorldGUID, reopened.WorldId, reopened.TilesWide, reopened.TilesHigh));
            Assert.Equal(1, CalamityState(after).GetInt("Reforges"));
            Assert.Equal(names, after.TileMap.Select(t => t.FullName));
            Assert.Equal(walls, after.WallMap.Select(w => w.FullName));
            Assert.Equal(entities, EntityIdentities(after));
            Assert.Equal(chests, after.ModChestItems.Count);
            Assert.Equal(mods, after.Header.GetList<string>("usedMods"));
            Assert.Equal(tiles.Length, after.ModTileGrid.Count);
            Assert.Equal(wallCells.Length, after.ModWallGrid.Count);
            foreach (var (position, tile) in tiles) Assert.Equal(tile, after.ModTileGrid[position]);
            foreach (var (position, wall) in wallCells) Assert.Equal(wall, after.ModWallGrid[position]);
            var restored = reopened.Chests.Single(c => c.X == 347 && c.Y == 626);
            Assert.Equal("Calamity chest", restored.Name);
            Assert.Equal("CalamityMod", restored.Items[1].ModName);
            Assert.Equal("EnchantedKnifeStaff", restored.Items[1].ModItemName);
            Assert.Equal(34, restored.Items[1].Prefix);
            Assert.Equal("CalamityGlobalItem", Assert.Single(restored.Items[1].ModGlobalData).GetString("name"));
        }
        finally { folder.Delete(recursive: true); }
    }
}
