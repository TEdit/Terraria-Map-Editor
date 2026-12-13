using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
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

    [AvaloniaTheory]
    [InlineData(360, 1)]
    [InlineData(380, 1.25)]
    [InlineData(440, 1.5)]
    public void SliderThumbsFitInsideEveryWorldPropertyRow(int width, double scale)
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
            Assert.Equal(22, sliders.Length);
            foreach (var slider in sliders)
            {
                var thumb = Assert.Single(slider.GetVisualDescendants().OfType<Thumb>());
                var top = thumb.TranslatePoint(default, slider)!.Value.Y;
                Assert.True(thumb.Bounds.Height > 0);
                Assert.InRange(top, 0, slider.Bounds.Height - thumb.Bounds.Height);
                Assert.InRange(Math.Abs(top + (thumb.Bounds.Height - slider.Bounds.Height) / 2), 0, 1 / scale);
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void CompactSidebarsKeepActionsWithinTheAvailableWidth()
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
                if (id != SidebarTab.Npc) Assert.NotEmpty(buttons);
                foreach (var button in buttons)
                {
                    var left = button.TranslatePoint(default, panel)!.Value.X;
                    Assert.True(left >= 0 && left + button.Bounds.Width <= panel.Bounds.Width + 1, id.ToString());
                    Assert.True(button.Bounds.Height >= 22);
                }
                if (id != SidebarTab.Creative)
                    Assert.True(Assert.Single(panel.GetVisualDescendants().OfType<ListBox>()).Bounds.Height > 50);
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void CanVisitEachSidebarWithoutEditingAndUseDedicatedWorldControls()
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
                Assert.False(doc.IsModified, id.ToString());
            }

            var panel = Assert.IsType<WorldPropertiesPanel>(window.Content);
            var controls = panel.GetVisualDescendants().ToList();
            var moon = controls.OfType<ComboBox>().First();
            Assert.Equal((byte)3, moon.SelectedValue);
            moon.SelectedIndex = 2;
            var title = controls.OfType<TextBox>().First();
            title.SetCurrentValue(TextBox.TextProperty, "Renamed");
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(2, world.MoonType);
            Assert.Equal("Renamed", world.Title);
            Assert.True(doc.IsModified);
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void BackgroundChoicesKeepTypedIdsFirstFramesTreeTopsAndLayerOrder()
    {
        var vm = new WorldPropertiesViewModel(NewWorld(), () => { });
        Assert.Contains(vm.TreeStyles, c => c.TreeTop >= 0 && c.Background == null && c.Id is int);
        Assert.Contains(vm.CaveBackgrounds, c => c.Background != null && c.Id is int);
        Assert.Contains(vm.SnowBackgrounds, c => c.Id is (byte)0 && c.TreeTop == 12);
        Assert.Contains(vm.JungleBackgrounds, c => c.Id is (byte)1 && c.TreeTop == 11);
        Assert.All(vm.UnderworldBackgrounds, c => Assert.True(c.Underworld));
        var style = new TEdit.Terraria.DataModel.BackgroundStyle
        {
            Textures = [51, 50, 49], SecondaryTextures = [12, -1]
        };
        Assert.Equal([51, 12, 50, 49], BackgroundPreview.Layers(style, false));
        Assert.Equal([51], BackgroundPreview.Layers(style, true));
    }

    [Fact]
    public void TimeWeatherAndTeamControlsUseWorldUnits()
    {
        var world = NewWorld();
        var dirty = false;
        var vm = new WorldPropertiesViewModel(world, () => dirty = true);
        vm.Clock = "7:30 PM";
        Assert.False(world.DayTime);
        Assert.Equal(0, world.Time);
        Assert.Equal(54000, vm.CycleTime);
        vm.Clock = "4:30 AM";
        Assert.True(world.DayTime);
        Assert.Equal(0, vm.CycleTime);
        vm.RainSlider = 50;
        Assert.Equal(216000, world.TempRainTime);
        vm.PermanentRain = true;
        Assert.Equal(5184000, world.TempRainTime);
        vm.PermanentRain = false;
        Assert.Equal(100, vm.RainSlider, 6);
        world.TeamBasedSpawnsSeed = true;
        var team = vm.TeamSpawns.First();
        team.X = world.TilesWide;
        Assert.False(dirty);
        team.X = 20;
        Assert.Equal(20, world.TeamSpawns[0].X);
        Assert.True(dirty);
    }

    [AvaloniaFact]
    public void VariantPickerChangesOnlyTheTargetNpcAndKeepsDistinctTextureKeys()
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
            var variants = Assert.Single(window.GetVisualDescendants().OfType<ComboBox>(), c => c.IsEffectivelyVisible);
            Assert.Equal(1, changes);
            Assert.NotEqual(TEdit5.Services.SpritePreviews.TownNpcStyle(empty.SpriteId, 0),
                TEdit5.Services.SpritePreviews.TownNpcStyle(empty.SpriteId, 1));
            variants.SelectedIndex = 1;
            Assert.Equal(1, world.NPCs.Single().TownNpcVariationIndex);
            Assert.Equal(2, changes);
            variants.SelectedIndex = -1;
            Assert.Equal(1, world.NPCs.Single().TownNpcVariationIndex);
        }
        finally { window.Close(); }
    }

    [Fact]
    public void NpcEditsTargetSpecificInstancesAndNavigateInTiles()
    {
        var world = NewWorld();
        var dirty = false;
        (int X, int Y) tile = default;
        var vm = new NpcPanelViewModel(world, () => dirty = true, (x, y) => tile = (x, y));
        var empty = vm.Results.First();
        vm.Add(empty);
        vm.Add(empty);
        var npc = Assert.Single(world.NPCs);
        Assert.True(dirty);
        var active = vm.Results.First();
        active.DisplayName = "Test resident";
        vm.Focus(active);
        Assert.Equal((world.SpawnX, world.SpawnY), tile);
        vm.Search = "Test resident";
        Assert.Equal(npc, Assert.Single(vm.Results).WorldNpc);
        vm.Search = "";
        world.NPCs.Add(new NPC { SpriteId = active.SpriteId, Name = active.Name });
        vm.Remove(vm.Results.First(n => n.IsDuplicateInstance));
        Assert.Equal(npc, Assert.Single(world.NPCs));
    }

    [Fact]
    public void BestiaryPreservesUnknownEntriesAndCombinesSharedBannerCounts()
    {
        var world = NewWorld();
        world.Bestiary.NPCKills["ModdedNpc"] = 10;
        var vm = new BestiaryViewModel(world, () => { });
        var group = vm.Entries.Where(e => e.Npc.IsKillCredit && e.Npc.BannerId >= 0)
            .GroupBy(e => e.Npc.BannerId).First(g => g.Count() > 1);
        group.First().Kills = 1200;
        group.Last().Kills = 20;
        vm.Filter = group.First().Npc.BestiaryId;
        Assert.Contains(group.First(), vm.Results);
        vm.UpdateKillTally();
        Assert.Equal(1220, world.KilledMobs[group.Key]);
        vm.Complete();
        Assert.Equal(1200, world.Bestiary.NPCKills[group.First().Npc.BestiaryId]);
        Assert.Equal(150, world.Bestiary.NPCKills[group.Last().Npc.BestiaryId]);
        vm.Reset();
        Assert.Equal(10, world.Bestiary.NPCKills["ModdedNpc"]);
        Assert.Equal(0, world.KilledMobs[group.Key]);
    }

    [Fact]
    public void BestiaryAndBannerColumnsSortWithoutLosingDraftOrGroupHeadings()
    {
        var world = NewWorld();
        var bestiary = new BestiaryViewModel(world, () => { });
        bestiary.Sort(NpcColumn.Id);
        Assert.Equal(bestiary.Entries.Min(e => e.Npc.Id), bestiary.Results.First().Npc.Id);
        bestiary.Sort(NpcColumn.Id);
        Assert.Equal(bestiary.Entries.Max(e => e.Npc.Id), bestiary.Results.First().Npc.Id);

        var banners = new BannersViewModel(world, () => { });
        Assert.Contains(banners.Results, row => row.TileId == 91 && row.U > 0);
        var entry = banners.Entries.First();
        entry.Count = 17;
        banners.Sort(NpcColumn.BestiaryIndex);
        Assert.Equal(banners.Categories.Count - 1, banners.Results.Count(row => row.ShowCategory));
        banners.Category = entry.LocalizedCategory;
        Assert.Single(banners.Results, row => row.ShowCategory);
        Assert.Equal(17, banners.Results.Single(row => row.Item == entry).Item.Count);
        Assert.Equal(banners.Results.Min(row => row.Item.BestiaryIndex), banners.Results.First().Item.BestiaryIndex);
    }

    [Fact]
    public void BannerAndPowerDraftsOnlyChangeWorldWhenSaved()
    {
        var world = NewWorld();
        var changes = 0;
        var banners = new BannersViewModel(world, () => changes++);
        var index = banners.Entries.First().TallyIndex;
        banners.SetAll(9999);
        Assert.Equal(0, world.ClaimableBanners[index]);
        banners.Save();
        Assert.Equal(9999, world.ClaimableBanners[index]);
        var vm = new CreativePowersViewModel(world, () => changes++) { TimeFrozen = true };
        Assert.Null(world.CreativePowers.GetPowerBool(CreativePowerId.time_setfrozen));
        vm.Save();
        Assert.True(world.CreativePowers.GetPowerBool(CreativePowerId.time_setfrozen));
        Assert.Equal(2, changes);
    }
}
