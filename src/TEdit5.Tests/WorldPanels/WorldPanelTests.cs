using TUnit.Assertions.Enums;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TEdit.Editor;
using TEdit.Terraria;
using TEdit.ViewModel;
using TEdit5.ViewModels;
using TEdit5.ViewModels.WorldPanels;
using TEdit5.Views.WorldPanels;

namespace TEdit5.Tests.WorldPanels;

public class WorldPanelTests
{
    private static World NewWorld() => new(1200, 4200, "World")
    {
        Version = WorldConfiguration.CompatibleVersion,
        DayTime = true,
        SpawnX = 100,
        SpawnY = 120,
        GroundLevel = 220,
        RockLevel = 320,
        MoonType = 3,
        SavedOreTiersCopper = 166
    };

    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments(360, 1)]
    [Arguments(380, 1.25)]
    [Arguments(440, 1.5)]
    public async Task SliderThumbsFitInsideEveryWorldPropertyRow(int width, double scale)
    {
        var tools = new ToolSelectionViewModel([]);
        using var doc = new DocumentViewModel(NewWorld(), tools, tools.TilePicker);
        var panel = WorldPanelFactory.Create(SidebarTab.WorldProperties, doc);
        var window = new Window { Width = width, Height = 600, Content = panel };
        try
        {
            window.Show();
            window.SetRenderScaling(scale);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var sliders = panel.GetVisualDescendants().OfType<Slider>().Where(s => s.IsEffectivelyVisible).ToArray();
            await Assert.That(sliders.Length).IsEqualTo(22);
            foreach (var slider in sliders)
            {
                var thumb = slider.GetVisualDescendants().OfType<Thumb>().ShouldHaveSingleItem();
                var top = thumb.TranslatePoint(default, slider)!.Value.Y;
                await Assert.That(thumb.Bounds.Height > 0).IsTrue();
                await Assert.That(top).IsBetween(0, slider.Bounds.Height - thumb.Bounds.Height);
                await Assert.That(Math.Abs(top + (thumb.Bounds.Height - slider.Bounds.Height) / 2)).IsBetween(0, 1 / scale);
            }
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task CompactSidebarsKeepActionsWithinTheAvailableWidth()
    {
        var tools = new ToolSelectionViewModel([]);
        using var doc = new DocumentViewModel(NewWorld(), tools, tools.TilePicker);
        var window = new Window { Height = 300, Width = 360 };
        window.Show();
        try
        {
            foreach (var id in new[] { SidebarTab.Npc, SidebarTab.Creative, SidebarTab.Bestiary, SidebarTab.Banners })
            {
                var panel = WorldPanelFactory.Create(id, doc);
                window.Content = panel;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var buttons = panel.GetVisualDescendants().OfType<Button>().Where(button =>
                    button.IsEffectivelyVisible && !button.GetVisualAncestors().OfType<ListBoxItem>().Any() &&
                    button.GetType() == typeof(Button)).ToArray();
                if (id != SidebarTab.Npc) await Assert.That(buttons).IsNotEmpty();
                foreach (var button in buttons)
                {
                    var left = button.TranslatePoint(default, panel)!.Value.X;
                    await Assert.That(left >= 0 && left + button.Bounds.Width <= panel.Bounds.Width + 1).IsTrue().Because(id.ToString());
                    await Assert.That(button.Bounds.Height >= 22).IsTrue();
                }
                if (id != SidebarTab.Creative)
                    await Assert.That(panel.GetVisualDescendants().OfType<ListBox>().ShouldHaveSingleItem().Bounds.Height > 50).IsTrue();
            }
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task CanVisitEachSidebarWithoutEditingAndUseDedicatedWorldControls()
    {
        var world = NewWorld();
        var tools = new ToolSelectionViewModel([]);
        using var doc = new DocumentViewModel(world, tools, tools.TilePicker);
        var window = new Window { Height = 660, Width = 390 };
        window.Show();
        try
        {
            foreach (var id in new[] { SidebarTab.Npc, SidebarTab.Creative, SidebarTab.Bestiary, SidebarTab.Banners, SidebarTab.WorldProperties })
            {
                window.Content = WorldPanelFactory.Create(id, doc);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                await Assert.That(doc.IsModified).IsFalse().Because(id.ToString());
            }

            var panel = window.Content.ShouldBeOfType<WorldPropertiesPanel>();
            var controls = panel.GetVisualDescendants().ToList();
            var moon = controls.OfType<ComboBox>().First();
            await Assert.That(moon.SelectedValue).IsEqualTo((byte)3);
            moon.SelectedIndex = 2;
            var title = controls.OfType<TextBox>().First();
            title.SetCurrentValue(TextBox.TextProperty, "Renamed");
            Dispatcher.UIThread.RunJobs();

            await Assert.That(world.MoonType).IsEqualTo(2);
            await Assert.That(world.Title).IsEqualTo("Renamed");
            await Assert.That(doc.IsModified).IsTrue();
        }
        finally
        {
            window.Close();
        }
    }

    [Test]
    public async Task BackgroundChoicesKeepTypedIdsFirstFramesTreeTopsAndLayerOrder()
    {
        var vm = new WorldPropertiesViewModel(NewWorld(), () => { });
        await Assert.That(vm.TreeStyles).Contains(c => c.TreeTop >= 0 && c.Background == null && c.Id is int);
        await Assert.That(vm.CaveBackgrounds).Contains(c => c.Background != null && c.Id is int);
        await Assert.That(vm.SnowBackgrounds).Contains(c => c.Id is (byte)0 && c.TreeTop == 12);
        await Assert.That(vm.JungleBackgrounds).Contains(c => c.Id is (byte)1 && c.TreeTop == 11);
        foreach (var c in vm.UnderworldBackgrounds) c.Underworld.ShouldBeTrue();
        var style = new TEdit.Terraria.DataModel.BackgroundStyle
        {
            Textures = [51, 50, 49], SecondaryTextures = [12, -1]
        };
        await Assert.That(BackgroundPreview.Layers(style, false)).IsEquivalentTo([51, 12, 50, 49], CollectionOrdering.Matching);
        await Assert.That(BackgroundPreview.Layers(style, true)).IsEquivalentTo([51], CollectionOrdering.Matching);
    }

    [Test]
    public async Task TimeWeatherAndTeamControlsUseWorldUnits()
    {
        var world = NewWorld();
        var dirty = false;
        var vm = new WorldPropertiesViewModel(world, () => dirty = true);
        vm.Clock = "7:30 PM";
        await Assert.That(world.DayTime).IsFalse();
        await Assert.That(world.Time).IsEqualTo(0);
        await Assert.That(vm.CycleTime).IsEqualTo(54000);
        vm.Clock = "4:30 AM";
        await Assert.That(world.DayTime).IsTrue();
        await Assert.That(vm.CycleTime).IsEqualTo(0);
        vm.RainSlider = 50;
        await Assert.That(world.TempRainTime).IsEqualTo(216000);
        vm.PermanentRain = true;
        await Assert.That(world.TempRainTime).IsEqualTo(5184000);
        vm.PermanentRain = false;
        await Assert.That(Math.Round(vm.RainSlider, 6)).IsEqualTo(Math.Round((double)100, 6));
        world.TeamBasedSpawnsSeed = true;
        var team = vm.TeamSpawns.First();
        team.X = world.TilesWide;
        await Assert.That(dirty).IsFalse();
        team.X = 20;
        await Assert.That(world.TeamSpawns[0].X).IsEqualTo(20);
        await Assert.That(dirty).IsTrue();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task VariantPickerChangesOnlyTheTargetNpcAndKeepsDistinctTextureKeys()
    {
        var world = NewWorld();
        int changes = 0;
        var vm = new NpcPanelViewModel(world, () => changes++, null);
        var empty = vm.Results.First(n => n.HasVariants && TEdit5.Services.SpritePreviews.TownNpcStyle(n.SpriteId, 0) != null);
        vm.Add(empty);
        vm.Search = empty.LocalizedName;
        var window = new Window { Width = 360, Height = 300, Content = new NpcPanel { DataContext = vm } };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var variants = window.GetVisualDescendants().OfType<ComboBox>().Where(c => c.IsEffectivelyVisible).ShouldHaveSingleItem();
            await Assert.That(changes).IsEqualTo(1);
            await Assert.That(TEdit5.Services.SpritePreviews.TownNpcStyle(empty.SpriteId, 1)).IsNotEqualTo(TEdit5.Services.SpritePreviews.TownNpcStyle(empty.SpriteId, 0));
            variants.SelectedIndex = 1;
            await Assert.That(world.NPCs.Single().TownNpcVariationIndex).IsEqualTo(1);
            await Assert.That(changes).IsEqualTo(2);
            variants.SelectedIndex = -1;
            await Assert.That(world.NPCs.Single().TownNpcVariationIndex).IsEqualTo(1);
        }
        finally { window.Close(); }
    }

    [Test]
    public async Task NpcEditsTargetSpecificInstancesAndNavigateInTiles()
    {
        var world = NewWorld();
        var dirty = false;
        (int X, int Y) tile = default;
        var vm = new NpcPanelViewModel(world, () => dirty = true, (x, y) => tile = (x, y));
        var empty = vm.Results.First();
        vm.Add(empty);
        vm.Add(empty);
        var npc = world.NPCs.ShouldHaveSingleItem();
        await Assert.That(dirty).IsTrue();
        var active = vm.Results.First();
        active.DisplayName = "Test resident";
        vm.Focus(active);
        await Assert.That(tile).IsEqualTo((world.SpawnX, world.SpawnY));
        vm.Search = "Test resident";
        await Assert.That(vm.Results.ShouldHaveSingleItem().WorldNpc).IsEqualTo(npc);
        vm.Search = "";
        world.NPCs.Add(new NPC { SpriteId = active.SpriteId, Name = active.Name });
        vm.Remove(vm.Results.First(n => n.IsDuplicateInstance));
        await Assert.That(world.NPCs.ShouldHaveSingleItem()).IsEqualTo(npc);
    }

    [Test]
    public async Task BestiaryPreservesUnknownEntriesAndCombinesSharedBannerCounts()
    {
        var world = NewWorld();
        world.Bestiary.NPCKills["ModdedNpc"] = 10;
        var vm = new BestiaryViewModel(world, () => { });
        var group = vm.Entries.Where(e => e.Npc.IsKillCredit && e.Npc.BannerId >= 0)
            .GroupBy(e => e.Npc.BannerId).First(g => g.Count() > 1);
        group.First().Kills = 1200;
        group.Last().Kills = 20;
        vm.Filter = group.First().Npc.BestiaryId;
        await Assert.That(vm.Results).Contains(group.First());
        vm.UpdateKillTally();
        await Assert.That(world.KilledMobs[group.Key]).IsEqualTo(1220);
        vm.Complete();
        await Assert.That(world.Bestiary.NPCKills[group.First().Npc.BestiaryId]).IsEqualTo(1200);
        await Assert.That(world.Bestiary.NPCKills[group.Last().Npc.BestiaryId]).IsEqualTo(150);
        vm.Reset();
        await Assert.That(world.Bestiary.NPCKills["ModdedNpc"]).IsEqualTo(10);
        await Assert.That(world.KilledMobs[group.Key]).IsEqualTo(0);
    }

    [Test]
    public async Task BestiaryAndBannerColumnsSortWithoutLosingDraftOrGroupHeadings()
    {
        var world = NewWorld();
        var bestiary = new BestiaryViewModel(world, () => { });
        bestiary.Sort(NpcColumn.Id);
        await Assert.That(bestiary.Results.First().Npc.Id).IsEqualTo(bestiary.Entries.Min(e => e.Npc.Id));
        bestiary.Sort(NpcColumn.Id);
        await Assert.That(bestiary.Results.First().Npc.Id).IsEqualTo(bestiary.Entries.Max(e => e.Npc.Id));

        var banners = new BannersViewModel(world, () => { });
        await Assert.That(banners.Results).Contains(row => row.TileId == 91 && row.U > 0);
        var entry = banners.Entries.First();
        entry.Count = 17;
        banners.Sort(NpcColumn.BestiaryIndex);
        await Assert.That(banners.Results.Count(row => row.ShowCategory)).IsEqualTo(banners.Categories.Count - 1);
        banners.Category = entry.LocalizedCategory;
        await Assert.That(banners.Results).HasSingleItem(row => row.ShowCategory);
        await Assert.That(banners.Results.Single(row => row.Item == entry).Item.Count).IsEqualTo(17);
        await Assert.That(banners.Results.First().Item.BestiaryIndex).IsEqualTo(banners.Results.Min(row => row.Item.BestiaryIndex));
    }

    [Test]
    public async Task BannerAndPowerDraftsOnlyChangeWorldWhenSaved()
    {
        var world = NewWorld();
        var changes = 0;
        var banners = new BannersViewModel(world, () => changes++);
        var index = banners.Entries.First().TallyIndex;
        banners.SetAll(9999);
        await Assert.That(world.ClaimableBanners[index]).IsEqualTo(0);
        banners.Save();
        await Assert.That(world.ClaimableBanners[index]).IsEqualTo(9999);
        var vm = new CreativePowersViewModel(world, () => changes++) { TimeFrozen = true };
        await Assert.That(world.CreativePowers.GetPowerBool(CreativePowerId.time_setfrozen)).IsNull();
        vm.Save();
        await Assert.That(world.CreativePowers.GetPowerBool(CreativePowerId.time_setfrozen)).IsTrue();
        await Assert.That(changes).IsEqualTo(2);
    }
}
