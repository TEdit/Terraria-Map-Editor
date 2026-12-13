using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit.Terraria.Player;
using TEdit5.ViewModels.Player;
using TEdit5.Views.Player;

namespace TEdit5.Tests.Player;

public sealed class PlayerEditorTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.plr");
    private readonly string _copy = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.plr");

    private PlayerEditorViewModel Load()
    {
        var player = new PlayerCharacter
        {
            Name = "Alex", CurrentLoadoutIndex = 1, Team = 3, Difficulty = 2,
            CreativeSacrifices = { ["DirtBlock"] = 40 }
        };
        player.Appearance.Hair = 5;
        player.Inventory[0] = new PlayerItem(2, 33, favorited: true);
        PlayerFile.Save(_path, player);
        return PlayerEditorViewModel.Load(_path);
    }

    [AvaloniaFact]
    public void SixTabsCanBeViewedWithoutEditing()
    {
        var panel = new PlayerEditorPanel();
        var window = new Window { Width = 360, Height = 660, Content = panel };
        window.Show();
        try
        {
            var editor = Load();
            panel.DataContext = editor;
            var tabs = panel.FindControl<TabControl>("Tabs")!;
            Assert.Equal(6, tabs.ItemCount);
            for (int i = 0; i < tabs.ItemCount; i++)
            {
                tabs.SelectedIndex = i;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.False(panel.IsModified, tabs.Items[i]?.ToString());
                Assert.True(tabs.IsEffectivelyVisible);
                if (i == 2)
                {
                    var banks = panel.FindControl<TabControl>("BankTabs")!;
                    Assert.Equal(4, banks.ItemCount);
                    banks.SelectedIndex = 3;
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    Assert.Same(editor.Player.Bank4[0], editor.Bank.Selected.Item);
                }
                if (i == 4)
                {
                    var stats = Assert.Single(tabs.GetVisualDescendants().OfType<PlayerStatsPanel>());
                    var rows = stats.FindControl<Grid>("Statistics")!.Children.OfType<NumericUpDown>();
                    Assert.Equal(5, rows.Select(row => row.Bounds.Y).Distinct().Count());
                }
                if (i <= 2)
                {
                    var slots = Assert.Single(tabs.GetVisualDescendants().OfType<PlayerSlotsPanel>());
                    Assert.IsType<PlayerSlotsViewModel>(slots.DataContext);
                    Assert.True(slots.GetVisualDescendants().OfType<ListBox>().Single().Bounds.Height > 0);
                }
            }

            Assert.Equal(1, editor.LoadoutIndex);
            Assert.Equal(3, editor.Player.Team);
            Assert.Equal(2, editor.Player.Difficulty);
            panel.FindControl<TextBox>("PlayerName")!.SetCurrentValue(TextBox.TextProperty, "Renamed");
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Renamed", editor.Player.Name);
            window.Content = null;
            Assert.True(panel.IsModified);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ShortSidebarKeepsExpandedColorsAndItemActionsReachable()
    {
        var panel = new PlayerEditorPanel { DataContext = Load() };
        var window = new Window { Width = 360, Height = 300, Content = panel };
        window.Show();
        try
        {
            var viewport = panel.FindControl<ScrollViewer>("PlayerViewport")!;
            var tabs = panel.FindControl<TabControl>("Tabs")!;
            var colors = Assert.Single(panel.GetVisualDescendants().OfType<Expander>());
            colors.IsExpanded = true;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.True(viewport.Extent.Height > viewport.Viewport.Height);
            Assert.True(viewport.Extent.Width <= viewport.Viewport.Width + 1);
            Assert.True(tabs.Bounds.Y >= colors.Bounds.Bottom);
            Assert.True(tabs.Bounds.Height >= 320);
            viewport.ScrollToEnd();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var slots = Assert.Single(tabs.GetVisualDescendants().OfType<PlayerSlotsPanel>());
            var list = slots.FindControl<ListBox>("SlotList")!;
            Assert.True(list.Bounds.Height >= 40);
            Assert.True(viewport.Offset.Y > 0);
            Assert.False(panel.IsModified);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task DetachedPanelCanCancelDiscardAndKeepPlayerChanges()
    {
        var editor = Load();
        var panel = new PlayerEditorPanel { DataContext = editor };
        var owner = new Window { Content = panel };
        owner.Show();
        try
        {
            Assert.True(await panel.ConfirmDiscardAsync(owner));
            editor.Player.StatMana = 40;
            owner.Content = null;
            var pending = panel.ConfirmDiscardAsync(owner);
            var dialog = Assert.Single(owner.OwnedWindows);
            dialog.Close(1);
            Assert.False(await pending);
            Assert.True(panel.IsModified);
            Assert.Equal(40, editor.Player.StatMana);

            pending = panel.ConfirmDiscardAsync(owner);
            Assert.Single(owner.OwnedWindows).Close(0);
            Assert.True(await pending);
        }
        finally { owner.Close(); }
    }

    [AvaloniaFact]
    public void ColorSlidersAndHexEditTheSameAppearanceField()
    {
        var editor = Load();
        Assert.Equal(7, editor.Colors.Length);
        var hair = editor.Colors[0];
        hair.Hex = "#FF0000";
        Assert.Equal(255, editor.Player.Appearance.HairColor.R);
        Assert.Equal(0, editor.Player.Appearance.HairColor.B);
        hair.Hue = 240;
        Assert.Equal("0000FF", hair.Hex);
        Assert.Equal(255, editor.Player.Appearance.HairColor.B);
        Assert.True(editor.IsModified);
    }

    [AvaloniaFact]
    public void SaveCopyRoundTripsEncryptedChangesAndRefusesToOverwrite()
    {
        var editor = Load();
        var original = File.ReadAllBytes(_path);
        Assert.Equal(40, Assert.Single(editor.Research).Count);
        editor.Player.Appearance.Hair = 42;
        Assert.True(editor.IsModified);
        editor.Player.Buffs[0].Type = 5;
        editor.Player.Buffs[0].Time = 1200;
        editor.Player.StatLifeMax = 180;
        editor.Player.UsedAegisFruit = true;
        Assert.Throws<IOException>(() => editor.SaveCopy(_path));
        Assert.True(editor.IsModified);
        editor.SaveCopy(_copy);
        Assert.False(editor.IsModified);
        Assert.Equal(original, File.ReadAllBytes(_path));

        var saved = PlayerFile.Load(_copy);
        Assert.Equal(42, saved.Appearance.Hair);
        Assert.Equal(180, saved.StatLifeMax);
        Assert.True(saved.UsedAegisFruit);
        Assert.Equal(5, saved.Buffs[0].Type);
        Assert.Equal(1200, saved.Buffs[0].Time);
        Assert.Equal(40, saved.CreativeSacrifices["DirtBlock"]);
        editor.Player.Name = "Changed";
        Assert.Throws<IOException>(() => editor.SaveCopy(_copy));
        Assert.True(editor.IsModified);
        Assert.Equal("Alex", PlayerFile.Load(_copy).Name);
    }

    [AvaloniaFact]
    public void ConfirmedSaveBacksUpExactOriginalAndDetectsExternalChanges()
    {
        var editor = Load();
        var original = File.ReadAllBytes(_path);
        editor.Player.Name = "Changed";
        var backup = editor.Save();
        try
        {
            Assert.Equal(original, File.ReadAllBytes(backup));
            Assert.Equal("Changed", PlayerFile.Load(_path).Name);
            Assert.False(editor.IsModified);
            editor.Player.Name = "Unsaved";
            PlayerFile.Save(_path, new PlayerCharacter { Name = "External" });
            Assert.Throws<IOException>(() => editor.Save());
            Assert.Equal("External", PlayerFile.Load(_path).Name);
            Assert.Equal(original, File.ReadAllBytes(backup));
            Assert.True(editor.IsModified);
        }
        finally { File.Delete(backup); }
    }

    [AvaloniaFact]
    public async Task SaveAsRequiresConfirmationAndBacksUpTheSelectedDestination()
    {
        var editor = Load();
        editor.Player.Name = "Chosen";
        PlayerFile.Save(_copy, new PlayerCharacter { Name = "Other" });
        var destination = File.ReadAllBytes(_copy);
        var backup = _copy + ".bak";
        try
        {
            Assert.False(await editor.SaveWithConfirmationAsync(_copy, (_, _) => Task.FromResult(false)));
            Assert.Equal(destination, File.ReadAllBytes(_copy));
            Assert.False(File.Exists(backup));
            Assert.Equal(_path, editor.FilePath);
            Assert.True(editor.IsModified);
            Assert.True(await editor.SaveWithConfirmationAsync(_copy, (title, prompt) =>
            {
                Assert.Equal(Language.player_editor_save, title);
                Assert.Contains(_copy, prompt);
                return Task.FromResult(true);
            }));
            Assert.Equal(destination, File.ReadAllBytes(backup));
            Assert.Equal("Chosen", PlayerFile.Load(_copy).Name);
            Assert.Equal("Alex", PlayerFile.Load(_path).Name);
            Assert.Equal(_copy, editor.FilePath);
            Assert.False(editor.IsModified);
        }
        finally { File.Delete(backup); }
    }

    [AvaloniaFact]
    public async Task ConflictPromptOnlyAuthorizesThePlayerVersionItDisplayed()
    {
        var editor = Load();
        editor.Player.Name = "Mine";
        PlayerFile.Save(_path, new PlayerCharacter { Name = "External" });
        var backup = _path + ".bak";
        try
        {
            await Assert.ThrowsAsync<IOException>(() => editor.SaveWithConfirmationAsync(_path, (title, _) =>
            {
                Assert.Equal(Language.dialog_player_modified_title, title);
                PlayerFile.Save(_path, new PlayerCharacter { Name = "Changed again" });
                return Task.FromResult(true);
            }));
            Assert.True(editor.IsModified);
            Assert.False(File.Exists(backup));
            Assert.Equal("Changed again", PlayerFile.Load(_path).Name);
            Assert.True(await editor.SaveWithConfirmationAsync(_path, (title, prompt) =>
            {
                Assert.Equal(Language.dialog_player_modified_title, title);
                Assert.Contains(_path, prompt);
                return Task.FromResult(true);
            }));
            Assert.Equal("Changed again", PlayerFile.Load(backup).Name);
            Assert.Equal("Mine", PlayerFile.Load(_path).Name);

            File.Delete(_path);
            Assert.False(await editor.SaveWithConfirmationAsync(_path, (_, _) => Task.FromResult(false)));
            Assert.False(File.Exists(_path));
            Assert.True(await editor.SaveWithConfirmationAsync(_path, (title, _) =>
                Task.FromResult(title == Language.dialog_player_modified_title)));
            Assert.Equal("Mine", PlayerFile.Load(_path).Name);
            Assert.Equal("Changed again", PlayerFile.Load(backup).Name);
        }
        finally { File.Delete(backup); }
    }

    [AvaloniaFact]
    public void EditingLoadoutsKeepsEquippedIndexAndSeparatesVisibility()
    {
        var editor = Load();
        editor.LoadoutIndex = 2;
        Assert.Same(editor.Player.Loadouts[2].Armor[0], editor.Equipment.Selected.Item);
        Assert.False(editor.IsModified);
        editor.Equipment.Selected.Visible = false;
        Assert.True(editor.IsModified);
        editor.Equipment.Assign(new PlayerItem(3, 20));
        editor.Equipment.AssignDye(new PlayerItem(4, 1));
        editor.Equipment.Copy();
        editor.Equipment.SelectedIndex = 1;
        editor.Equipment.Paste();
        Assert.Equal(4, editor.Equipment.Selected.Dye!.NetId);
        Assert.Equal(3, editor.Equipment.Selected.Item.NetId);
        Assert.Same(editor.Equipment.Slots[1].Dye, editor.Equipment.Slots[4].Dye);
        editor.Equipment.Clear();
        Assert.Equal(0, editor.Equipment.Selected.Dye.NetId);
        editor.LoadoutIndex = 1;
        Assert.Same(editor.Player.Armor[0], editor.Equipment.Selected.Item);
        editor.Equipment.Assign(new PlayerItem(5, 1));
        editor.Equipment.SelectedIndex = PlayerConstants.MaxArmorSlots;
        editor.Equipment.Selected.Visible = false;
        editor.SaveCopy(_copy);

        var result = PlayerFile.Load(_copy);
        Assert.Equal(1, result.CurrentLoadoutIndex);
        Assert.True(result.Loadouts[2].Hide[0]);
        Assert.False(result.HideVisibleAccessory[0]);
        Assert.Equal(1, result.HideMisc);
        Assert.Equal(5, result.Armor[0].NetId);
        Assert.Equal(3, result.Loadouts[2].Armor[0].NetId);
        Assert.Equal(4, result.Loadouts[2].Dye[0].NetId);
    }

    [AvaloniaFact]
    public void PortraitFollowsViewedLoadoutVanityDyesAndVisibility()
    {
        var editor = Load();
        int updates = 0;
        editor.PortraitChanged += () => updates++;
        editor.ShowArmorPreview = false;
        Assert.Null(PlayerOutfit.Resolve(editor).Head);
        editor.ShowArmorPreview = true;
        Assert.False(editor.IsModified);
        Assert.Equal(2, updates);

        var head = WorldConfiguration.ArmorHeadItems.Values.First(i => i.Id > 0);
        var vanity = WorldConfiguration.ArmorHeadItems.Values.First(i => i.Id > 0 && i.Head != head.Head);
        var dye = editor.Dyes.First();
        editor.Equipment.Assign(new PlayerItem(head.Id, 1));
        editor.Equipment.AssignDye(new PlayerItem(dye.Id, 1));
        Assert.Equal(head.Head, PlayerOutfit.Resolve(editor).Head);
        Assert.Equal(WorldConfiguration.DyeColorById[dye.Id].Color, PlayerOutfit.Resolve(editor).HeadDye);
        editor.Equipment.SelectedIndex = 3;
        editor.Equipment.Assign(new PlayerItem(vanity.Id, 1));
        Assert.Equal(vanity.Head, PlayerOutfit.Resolve(editor).Head);
        editor.Equipment.Slots[0].Visible = false;
        Assert.Null(PlayerOutfit.Resolve(editor).Head);
        editor.Equipment.Slots[0].Visible = true;
        editor.LoadoutIndex = 0;
        Assert.Null(PlayerOutfit.Resolve(editor).Head);
        editor.LoadoutIndex = 1;
        Assert.Equal(vanity.Head, PlayerOutfit.Resolve(editor).Head);
        Assert.True(updates >= 9);
    }

    [AvaloniaFact]
    public void AppearanceAndEquipmentPickersUseSharedCatalogsAndWriteSelectedSlotOnly()
    {
        var editor = Load();
        var panel = new PlayerEditorPanel { DataContext = editor };
        var window = new Window { Width = 360, Height = 660, Content = panel };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.False(editor.IsModified);
            Assert.Equal(PlayerConstants.MaxHairStyles, editor.HairStyles.Length);
            Assert.Equal(10, editor.SkinVariants.Length);
            panel.FindControl<ComboBox>("HairPicker")!.SelectedIndex = 9;
            panel.FindControl<ComboBox>("SkinPicker")!.SelectedIndex = 6;
            Assert.Equal(9, editor.Player.Appearance.Hair);
            Assert.Equal(6, editor.Player.Appearance.SkinVariant);
            var slots = Assert.Single(panel.GetVisualDescendants().OfType<PlayerSlotsPanel>());
            var list = slots.FindControl<ListBox>("SlotList")!;
            Assert.Equal(SelectionMode.Single, list.SelectionMode);
            Assert.Same(editor.Heads, editor.Equipment.Choices);
            list.SelectedIndex = 1;
            Assert.Same(editor.Bodies, editor.Equipment.Choices);
            list.SelectedIndex = 5;
            Assert.Same(editor.Legs, editor.Equipment.Choices);
            list.SelectedIndex = 6;
            Assert.Same(editor.Accessories, editor.Equipment.Choices);
            editor.Equipment.Assign(new PlayerItem(editor.Accessories.First().Id, 1));
            var prefix = slots.FindControl<ComboBox>("PrefixPicker")!;
            prefix.SelectedIndex = 1;
            Assert.Equal(editor.Prefixes[1].Id, editor.Equipment.Slots[6].Item.Prefix);
            list.SelectedIndex = 0;
            Assert.Equal(0, editor.Equipment.Selected.Item.Prefix);
            Assert.Equal(editor.Prefixes[1].Id, editor.Equipment.Slots[6].Item.Prefix);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void InventoryCopiesAcrossAllBanksWithIndependentStacks()
    {
        var editor = Load();
        editor.Inventory.Copy();
        Assert.False(editor.IsModified);
        editor.Inventory.Clear();
        Assert.True(editor.IsModified);
        for (int i = 0; i < 4; i++)
        {
            editor.BankIndex = i;
            editor.Bank.Paste();
            Assert.Equal(33, editor.Bank.Selected.Item.StackSize);
            Assert.Equal(i == 3, editor.Bank.Selected.Item.Favorited);
            editor.Bank.Selected.Item.StackSize = i + 1;
        }
        editor.SaveCopy(_copy);

        var result = PlayerFile.Load(_copy);
        Assert.Equal(0, result.Inventory[0].NetId);
        Assert.Equal(1, result.Bank1[0].StackSize);
        Assert.Equal(2, result.Bank2[0].StackSize);
        Assert.Equal(3, result.Bank3[0].StackSize);
        Assert.Equal(4, result.Bank4[0].StackSize);
        Assert.True(result.Bank4[0].Favorited);
    }

    public void Dispose()
    {
        File.Delete(_path);
        File.Delete(_copy);
    }
}
