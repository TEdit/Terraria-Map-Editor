using TEdit.Editor.Search;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using TEdit.Geometry;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit.Terraria.TModLoader;
using TEdit.ViewModel;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Inspect;
using TEdit5.Views.Inspect;

namespace TEdit5.Tests.Inspect;

[NotInParallel]
public class FindParityTests
{
    private static World NewWorld() => new(32, 40, nameof(FindParityTests))
        { Tiles = new Tile[40, 32], Version = WorldConfiguration.CompatibleVersion };

    [Test]
    public async Task AllHitsSurviveTheRowLimitAndARestrictedSearchReplacesThem()
    {
        var world = NewWorld();
        var query = new WorldQuery([new(QueryCategory.Tiles, -1, Language.common_air)]);
        var results = query.Find(world, true);
        await Assert.That(results.Rows.Count).IsEqualTo(1000);
        await Assert.That(results.Total).IsEqualTo(1280);
        await Assert.That(results.IsHighlighted(39, 31)).IsTrue();
        await Assert.That(results.IsHighlighted(40, 0)).IsFalse();
        await Assert.That(results.IsHighlighted(-1, 1)).IsFalse();
        var restricted = query.Find(world, false, new RectangleInt32(0, 0, 3, 2));
        await Assert.That(restricted.IsHighlighted(2, 1)).IsTrue();
        await Assert.That(restricted.IsHighlighted(39, 31)).IsFalse();
        await Assert.That(new WorldQuery([]).Find(world, false).HasOverlay).IsFalse();
        await Assert.That(new SearchResults(results.Rows, 1000).HasOverlay).IsFalse();
    }

    [Test]
    public async Task ContainerAndPartialSpriteHitsHighlightTheWholeFootprint()
    {
        var world = NewWorld();
        var chest = new Chest(1, 1);
        chest.Items[0] = new Item(1, 1);
        world.Chests.Add(chest);
        for (int x = 0; x < 2; x++)
        for (int y = 0; y < 2; y++)
            world.Tiles[1 + x, 1 + y] = new Tile { IsActive = true, Type = 21, U = (short)(18 * x), V = (short)(18 * y) };
        var contents = new WorldQuery([new(QueryCategory.Items, 1, "1")]).Find(world, false);
        var fragment = new WorldQuery([new(QueryCategory.Sprites, 21, "21")])
            .Find(world, false, new RectangleInt32(2, 2, 1, 1));
        foreach (var result in new[] { contents, fragment })
        {
            await Assert.That(result.Rows).HasSingleItem();
            for (int x = 0; x < 4; x++)
            for (int y = 0; y < 4; y++)
                await Assert.That(result.IsHighlighted(x, y)).IsEqualTo(x is 1 or 2 && y is 1 or 2);
        }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task ReusedVirtualIdsResolveAgainstTheActiveWorldInBothPickers()
    {
        var tools = new ToolSelectionViewModel([]);
        foreach (var mod in new[] { "PreviousProbe", "CurrentProbe", null })
        {
            var world = NewWorld();
            if (mod != null)
            {
                var data = new TwldData
                {
                    TileMap = [new() { ModName = mod, Name = "CoralTile" }],
                    WallMap = [new() { ModName = mod, Name = "CoralWall" }]
                };
                data.VirtualTileIdToMapIndex[(ushort)WorldConfiguration.TileCount] = 0;
                data.VirtualWallIdToMapIndex[(ushort)WorldConfiguration.WallCount] = 0;
                world.TwldData = data;
            }
            using var doc = new DocumentViewModel(world, tools, tools.TilePicker);
            foreach (var picker in new[] { doc.Inspection.FindPicker, doc.Inspection.FilterPicker })
            {
                int first = picker == doc.Inspection.FindPicker ? 1 : 0;
                for (int i = 0; i < 2; i++)
                {
                    picker.Tab = first + i;
                    picker.Search = "Probe";
                    if (mod == null) await Assert.That(picker.Rows).IsEmpty();
                    else await Assert.That(picker.Rows.ShouldHaveSingleItem().Label).Contains(mod);
                }
            }
        }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task SamplingAnExistingSpriteSwitchesSourceAndClearsAStaleSearch()
    {
        await Assert.That(new SpriteBrowserViewModel(NewWorld()).Vanilla).IsTrue();
        var vanilla = new TEdit.Terraria.Objects.TileProperty { Id = 21, Name = "First", IsFramed = true,
            Frames = [new() { Name = "Chest", Size = new(2, 2) }] };
        var mod = new TEdit.Terraria.Objects.TileProperty { Id = WorldConfiguration.TileCount, Name = "Probe:Sprite", IsFramed = true };
        var picker = new SpriteBrowserViewModel([vanilla, mod]) { Vanilla = true, Filter = "Chest" };
        var target = picker.AllSheets.Single(sheet => sheet.Tile == mod.Id).Default;
        picker.Pick(target);
        await Assert.That(picker.Mods).IsTrue();
        await Assert.That(picker.Filter).IsEqualTo("");
        await Assert.That(picker.SelectedStyle).IsSameReferenceAs(target);
        await Assert.That(picker.Styles.ShouldHaveSingleItem()).IsSameReferenceAs(target);
        picker.Pick(picker.AllSheets.Single(sheet => sheet.Tile == vanilla.Id).Default);
        await Assert.That(picker.Vanilla).IsTrue();
        await Assert.That(picker.SelectedSheet!.Tile).IsEqualTo(21);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task ApplyingCustomFilterRemembersModeAmountAndColor()
    {
        var tools = new ToolSelectionViewModel([]);
        using var doc = new DocumentViewModel(NewWorld(), tools, tools.TilePicker);
        var panel = QueryPanels.Filter(doc);
        var window = new Window { Width = 380, Height = 840, Content = panel };
        try
        {
            window.Show();
            window.UpdateLayout();
            var controls = panel.GetVisualDescendants().OfType<Control>().ToArray();
            doc.Inspection.FilterPicker.Rows.First().IsChecked = true;
            controls.OfType<ComboBox>().Single().SelectedIndex = (int)FilterBackground.Custom;
            var pick = controls.OfType<Button>().Single(b => b.Flyout is Flyout { Content: StackPanel });
            var flyout = pick.Flyout.ShouldBeOfType<Flyout>();
            var channels = flyout.Content.ShouldBeOfType<StackPanel>().Children.OfType<Grid>()
                .Select(g => g.Children.OfType<Slider>().Single()).ToArray();
            channels[0].Value = 128;
            channels[1].Value = 32;
            channels[2].Value = 64;
            controls.OfType<Slider>().First().Value = 42;
            controls.OfType<CheckBox>().Single(b => Equals(b.Content, Language.menu_filter_hide)).IsChecked = true;
            var apply = controls.OfType<Button>().Single(b => Equals(b.Content, Language.menu_filter_apply));
            apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            for (int i = 0; i < 100 && doc.Inspection.Filter == null; i++) await Task.Delay(10);
            await Assert.That(doc.Inspection.IsFilterEnabled).IsTrue();
            await Assert.That(doc.Inspection.Filter!.BackgroundArgb).IsEqualTo(0xff802040u);
            await Assert.That(doc.Layers.FilterMode).IsEqualTo(FilterManager.FilterMode.Hide);
            await Assert.That(doc.Layers.FilterDarkenAmount).IsEqualTo(42);
        }
        finally { window.Close(); }
    }
}
