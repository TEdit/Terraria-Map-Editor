using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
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

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task SixTabsCanBeViewedWithoutEditing()
    {
        var panel = new PlayerEditorPanel();
        var window = new Window { Width = 360, Height = 660, Content = panel };
        window.Show();
        try
        {
            var editor = Load();
            panel.DataContext = editor;
            var tabs = panel.FindControl<TabControl>("Tabs")!;
            await Assert.That(tabs.ItemCount).IsEqualTo(6);
            for (int i = 0; i < tabs.ItemCount; i++)
            {
                tabs.SelectedIndex = i;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                await Assert.That(panel.IsModified).IsFalse().Because(tabs.Items[i]?.ToString() ?? i.ToString());
                await Assert.That(tabs.IsEffectivelyVisible).IsTrue();
                if (i == 2)
                {
                    var banks = panel.FindControl<TabControl>("BankTabs")!;
                    await Assert.That(banks.ItemCount).IsEqualTo(4);
                    banks.SelectedIndex = 3;
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    await Assert.That(editor.Bank.Selected.Item).IsSameReferenceAs(editor.Player.Bank4[0]);
                }
                if (i == 4)
                {
                    var stats = tabs.GetVisualDescendants().OfType<PlayerStatsPanel>().ShouldHaveSingleItem();
                    var rows = stats.FindControl<Grid>("Statistics")!.Children.OfType<NumericUpDown>();
                    await Assert.That(rows.Select(row => row.Bounds.Y).Distinct().Count()).IsEqualTo(5);
                }
                if (i <= 2)
                {
                    var slots = tabs.GetVisualDescendants().OfType<PlayerSlotsPanel>().ShouldHaveSingleItem();
                    slots.DataContext.ShouldBeOfType<PlayerSlotsViewModel>();
                    await Assert.That(slots.GetVisualDescendants().OfType<ListBox>().Single().Bounds.Height > 0).IsTrue();
                }
            }

            await Assert.That(editor.LoadoutIndex).IsEqualTo(1);
            await Assert.That(editor.Player.Team).IsEqualTo(3);
            await Assert.That(editor.Player.Difficulty).IsEqualTo(2);
            panel.FindControl<TextBox>("PlayerName")!.SetCurrentValue(TextBox.TextProperty, "Renamed");
            Dispatcher.UIThread.RunJobs();
            await Assert.That(editor.Player.Name).IsEqualTo("Renamed");
            window.Content = null;
            await Assert.That(panel.IsModified).IsTrue();
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task ShortSidebarKeepsExpandedColorsAndItemActionsReachable()
    {
        var panel = new PlayerEditorPanel { DataContext = Load() };
        var window = new Window { Width = 360, Height = 300, Content = panel };
        window.Show();
        try
        {
            var viewport = panel.FindControl<ScrollViewer>("PlayerViewport")!;
            var tabs = panel.FindControl<TabControl>("Tabs")!;
            var appearance = panel.FindControl<ScrollViewer>("AppearanceViewport")!;
            var switchPane = panel.FindControl<Button>("SwitchPane")!;
            var toggle = switchPane.TranslatePoint(new Point(12, 12), window)!.Value;
            window.MouseDown(toggle, MouseButton.Left);
            window.MouseUp(toggle, MouseButton.Left);
            var colors = panel.GetVisualDescendants().OfType<Expander>().ShouldHaveSingleItem();
            colors.IsExpanded = true;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            await Assert.That(tabs.IsVisible).IsFalse();
            await Assert.That(appearance.IsVisible).IsTrue();
            await Assert.That(viewport.Extent.Width <= viewport.Viewport.Width + 1).IsTrue();
            await Assert.That(appearance.Extent.Height > appearance.Viewport.Height).IsTrue();
            appearance.ScrollToEnd();
            window.UpdateLayout();
            await Assert.That(appearance.Offset.Y > 0).IsTrue();
            switchPane.Focus();
            window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            await Assert.That(tabs.IsVisible).IsTrue();
            await Assert.That(appearance.IsVisible).IsFalse();
            await Assert.That(tabs.Bounds.Height >= 290).IsTrue();
            viewport.ScrollToEnd();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var slots = tabs.GetVisualDescendants().OfType<PlayerSlotsPanel>().ShouldHaveSingleItem();
            var list = slots.FindControl<ListBox>("SlotList")!;
            await Assert.That(list.Bounds.Height >= 40).IsTrue();
            await Assert.That(viewport.Offset.Y > 0).IsTrue();
            await Assert.That(panel.IsModified).IsFalse();
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments(358, 720)]
    [Arguments(300, 380)]
    [Arguments(230, 300)]
    public async Task InventoryAndBankScrollIndependentlyOfAppearanceAndItemActions(int width, int height)
    {
        var panel = new PlayerEditorPanel { DataContext = Load() };
        var window = new Window { Width = width, Height = height, Content = panel };
        window.Show();
        try
        {
            void Layout()
            {
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }
            var tabs = panel.FindControl<TabControl>("Tabs")!;
            var viewport = panel.FindControl<ScrollViewer>("PlayerViewport")!;
            var appearance = panel.FindControl<ScrollViewer>("AppearanceViewport")!;
            if (appearance.IsVisible) appearance.GetVisualDescendants().OfType<Expander>().Single().IsExpanded = true;
            Layout();
            foreach (var tab in new[] { 1, 2 })
            {
                tabs.SelectedIndex = tab;
                Layout();
                viewport.ScrollToEnd();
                Layout();
                var slots = tabs.GetVisualDescendants().OfType<PlayerSlotsPanel>().Single();
                var list = slots.FindControl<ListBox>("SlotList")!;
                var picker = slots.FindControl<AutoCompleteBox>("ItemPicker")!;
                var start = list.TranslatePoint(default, window)!.Value;
                var action = picker.TranslatePoint(default, window)!.Value;
                var outerOffset = viewport.Offset;
                var appearanceOffset = appearance.Offset;
                var y = Math.Max(start.Y, viewport.TranslatePoint(default, window)!.Value.Y) + 10;
                await Assert.That(list.Bounds.Height >= (height >= 700 ? 200 : 70)).IsTrue();
                await Assert.That(y < start.Y + list.Bounds.Height).IsTrue();
                await Assert.That(action.Y + picker.Bounds.Height <= window.Height).IsTrue();
                var point = new Point(start.X + 20, y);
                window.MouseMove(point);
                window.MouseWheel(point, new Vector(0, -1));
                Layout();
                await Assert.That(list.Scroll!.Offset.Y).IsGreaterThan(0);
                await Assert.That(viewport.Offset).IsEqualTo(outerOffset);
                await Assert.That(appearance.Offset).IsEqualTo(appearanceOffset);
                await Assert.That(picker.TranslatePoint(default, window)!.Value).IsEqualTo(action);
                list.ScrollIntoView(list.ItemCount - 1);
                Layout();
                await Assert.That(list.ContainerFromIndex(list.ItemCount - 1)).IsNotNull();
            }
            await Assert.That(panel.IsModified).IsFalse();
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task CompactAppearanceSwitchKeepsSelectionAndUnsavedFieldsAcrossResize()
    {
        var editor = Load();
        var panel = new PlayerEditorPanel { DataContext = editor };
        var window = new Window { Width = 300, Height = 380, Content = panel };
        window.Show();
        try
        {
            var tabs = panel.FindControl<TabControl>("Tabs")!;
            var appearance = panel.FindControl<ScrollViewer>("AppearanceViewport")!;
            var switchPane = panel.FindControl<Button>("SwitchPane")!;
            tabs.SelectedIndex = 1;
            window.UpdateLayout();
            var list = panel.GetVisualDescendants().OfType<PlayerSlotsPanel>().Single().FindControl<ListBox>("SlotList")!;
            list.SelectedIndex = 4;
            switchPane.Focus();
            window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
            window.UpdateLayout();
            await Assert.That(appearance.IsVisible && !tabs.IsVisible).IsTrue();
            panel.FindControl<TextBox>("PlayerName")!.SetCurrentValue(TextBox.TextProperty, "Riley");
            window.Height = 720;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            await Assert.That(appearance.IsVisible && tabs.IsVisible && !switchPane.IsVisible).IsTrue();
            await Assert.That(tabs.SelectedIndex).IsEqualTo(1);
            await Assert.That(list.SelectedIndex).IsEqualTo(4);
            await Assert.That(editor.Player.Name).IsEqualTo("Riley");
            await Assert.That(panel.IsModified).IsTrue();
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task DetachedPanelCanCancelDiscardAndKeepPlayerChanges()
    {
        var editor = Load();
        var panel = new PlayerEditorPanel { DataContext = editor };
        var owner = new Window { Content = panel };
        owner.Show();
        try
        {
            await Assert.That(await panel.ConfirmDiscardAsync(owner)).IsTrue();
            editor.Player.StatMana = 40;
            owner.Content = null;
            var pending = panel.ConfirmDiscardAsync(owner);
            var dialog = owner.OwnedWindows.ShouldHaveSingleItem();
            dialog.Close(1);
            await Assert.That(await pending).IsFalse();
            await Assert.That(panel.IsModified).IsTrue();
            await Assert.That(editor.Player.StatMana).IsEqualTo(40);

            pending = panel.ConfirmDiscardAsync(owner);
            owner.OwnedWindows.ShouldHaveSingleItem().Close(0);
            await Assert.That(await pending).IsTrue();
        }
        finally { owner.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task ColorSlidersAndHexEditTheSameAppearanceField()
    {
        var editor = Load();
        await Assert.That(editor.Colors.Length).IsEqualTo(7);
        var hair = editor.Colors[0];
        hair.Hex = "#FF0000";
        await Assert.That(editor.Player.Appearance.HairColor.R).IsEqualTo(255);
        await Assert.That(editor.Player.Appearance.HairColor.B).IsEqualTo(0);
        hair.Hue = 240;
        await Assert.That(hair.Hex).IsEqualTo("0000FF");
        await Assert.That(editor.Player.Appearance.HairColor.B).IsEqualTo(255);
        await Assert.That(editor.IsModified).IsTrue();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task SaveCopyRoundTripsEncryptedChangesAndRefusesToOverwrite()
    {
        var editor = Load();
        var original = File.ReadAllBytes(_path);
        await Assert.That(editor.Research.ShouldHaveSingleItem().Count).IsEqualTo(40);
        editor.Player.Appearance.Hair = 42;
        await Assert.That(editor.IsModified).IsTrue();
        editor.Player.Buffs[0].Type = 5;
        editor.Player.Buffs[0].Time = 1200;
        editor.Player.StatLifeMax = 180;
        editor.Player.UsedAegisFruit = true;
        await Assert.That(() => editor.SaveCopy(_path)).ThrowsExactly<IOException>();
        await Assert.That(editor.IsModified).IsTrue();
        editor.SaveCopy(_copy);
        await Assert.That(editor.IsModified).IsFalse();
        await Assert.That(File.ReadAllBytes(_path).AsSpan().SequenceEqual(original)).IsTrue();

        var saved = PlayerFile.Load(_copy);
        await Assert.That(saved.Appearance.Hair).IsEqualTo(42);
        await Assert.That(saved.StatLifeMax).IsEqualTo(180);
        await Assert.That(saved.UsedAegisFruit).IsTrue();
        await Assert.That(saved.Buffs[0].Type).IsEqualTo(5);
        await Assert.That(saved.Buffs[0].Time).IsEqualTo(1200);
        await Assert.That(saved.CreativeSacrifices["DirtBlock"]).IsEqualTo(40);
        editor.Player.Name = "Changed";
        await Assert.That(() => editor.SaveCopy(_copy)).ThrowsExactly<IOException>();
        await Assert.That(editor.IsModified).IsTrue();
        await Assert.That(PlayerFile.Load(_copy).Name).IsEqualTo("Alex");
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task ConfirmedSaveBacksUpExactOriginalAndDetectsExternalChanges()
    {
        var editor = Load();
        var original = File.ReadAllBytes(_path);
        editor.Player.Name = "Changed";
        var backup = editor.Save();
        try
        {
            await Assert.That(File.ReadAllBytes(backup).AsSpan().SequenceEqual(original)).IsTrue();
            await Assert.That(PlayerFile.Load(_path).Name).IsEqualTo("Changed");
            await Assert.That(editor.IsModified).IsFalse();
            editor.Player.Name = "Unsaved";
            PlayerFile.Save(_path, new PlayerCharacter { Name = "External" });
            await Assert.That(() => editor.Save()).ThrowsExactly<IOException>();
            await Assert.That(PlayerFile.Load(_path).Name).IsEqualTo("External");
            await Assert.That(File.ReadAllBytes(backup).AsSpan().SequenceEqual(original)).IsTrue();
            await Assert.That(editor.IsModified).IsTrue();
        }
        finally { File.Delete(backup); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task SaveAsRequiresConfirmationAndBacksUpTheSelectedDestination()
    {
        var editor = Load();
        editor.Player.Name = "Chosen";
        PlayerFile.Save(_copy, new PlayerCharacter { Name = "Other" });
        var destination = File.ReadAllBytes(_copy);
        var backup = _copy + ".bak";
        try
        {
            await Assert.That(await editor.SaveWithConfirmationAsync(_copy, (_, _) => Task.FromResult(false))).IsFalse();
            await Assert.That(File.ReadAllBytes(_copy).AsSpan().SequenceEqual(destination)).IsTrue();
            await Assert.That(File.Exists(backup)).IsFalse();
            await Assert.That(editor.FilePath).IsEqualTo(_path);
            await Assert.That(editor.IsModified).IsTrue();
            await Assert.That(await editor.SaveWithConfirmationAsync(_copy, (title, prompt) =>
            {
                title.ShouldBe(Language.player_editor_save);
                prompt.ShouldContain(_copy);
                return Task.FromResult(true);
            })).IsTrue();
            await Assert.That(File.ReadAllBytes(backup).AsSpan().SequenceEqual(destination)).IsTrue();
            await Assert.That(PlayerFile.Load(_copy).Name).IsEqualTo("Chosen");
            await Assert.That(PlayerFile.Load(_path).Name).IsEqualTo("Alex");
            await Assert.That(editor.FilePath).IsEqualTo(_copy);
            await Assert.That(editor.IsModified).IsFalse();
        }
        finally { File.Delete(backup); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task ConflictPromptOnlyAuthorizesThePlayerVersionItDisplayed()
    {
        var editor = Load();
        editor.Player.Name = "Mine";
        PlayerFile.Save(_path, new PlayerCharacter { Name = "External" });
        var backup = _path + ".bak";
        try
        {
            await Assert.That(() => editor.SaveWithConfirmationAsync(_path, (title, _) =>
            {
                title.ShouldBe(Language.dialog_player_modified_title);
                PlayerFile.Save(_path, new PlayerCharacter { Name = "Changed again" });
                return Task.FromResult(true);
            })).ThrowsExactly<IOException>();
            await Assert.That(editor.IsModified).IsTrue();
            await Assert.That(File.Exists(backup)).IsFalse();
            await Assert.That(PlayerFile.Load(_path).Name).IsEqualTo("Changed again");
            await Assert.That(await editor.SaveWithConfirmationAsync(_path, (title, prompt) =>
            {
                title.ShouldBe(Language.dialog_player_modified_title);
                prompt.ShouldContain(_path);
                return Task.FromResult(true);
            })).IsTrue();
            await Assert.That(PlayerFile.Load(backup).Name).IsEqualTo("Changed again");
            await Assert.That(PlayerFile.Load(_path).Name).IsEqualTo("Mine");

            File.Delete(_path);
            await Assert.That(await editor.SaveWithConfirmationAsync(_path, (_, _) => Task.FromResult(false))).IsFalse();
            await Assert.That(File.Exists(_path)).IsFalse();
            await Assert.That(await editor.SaveWithConfirmationAsync(_path, (title, _) =>
                Task.FromResult(title == Language.dialog_player_modified_title))).IsTrue();
            await Assert.That(PlayerFile.Load(_path).Name).IsEqualTo("Mine");
            await Assert.That(PlayerFile.Load(backup).Name).IsEqualTo("Changed again");
        }
        finally { File.Delete(backup); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task EditingLoadoutsKeepsEquippedIndexAndSeparatesVisibility()
    {
        var editor = Load();
        editor.LoadoutIndex = 2;
        await Assert.That(editor.Equipment.Selected.Item).IsSameReferenceAs(editor.Player.Loadouts[2].Armor[0]);
        await Assert.That(editor.IsModified).IsFalse();
        editor.Equipment.Selected.Visible = false;
        await Assert.That(editor.IsModified).IsTrue();
        editor.Equipment.Assign(new PlayerItem(3, 20));
        editor.Equipment.AssignDye(new PlayerItem(4, 1));
        editor.Equipment.Copy();
        editor.Equipment.SelectedIndex = 1;
        editor.Equipment.Paste();
        await Assert.That(editor.Equipment.Selected.Dye!.NetId).IsEqualTo(4);
        await Assert.That(editor.Equipment.Selected.Item.NetId).IsEqualTo(3);
        await Assert.That(editor.Equipment.Slots[4].Dye).IsSameReferenceAs(editor.Equipment.Slots[1].Dye);
        editor.Equipment.Clear();
        await Assert.That(editor.Equipment.Selected.Dye.NetId).IsEqualTo(0);
        editor.LoadoutIndex = 1;
        await Assert.That(editor.Equipment.Selected.Item).IsSameReferenceAs(editor.Player.Armor[0]);
        editor.Equipment.Assign(new PlayerItem(5, 1));
        editor.Equipment.SelectedIndex = PlayerConstants.MaxArmorSlots;
        editor.Equipment.Selected.Visible = false;
        editor.SaveCopy(_copy);

        var result = PlayerFile.Load(_copy);
        await Assert.That(result.CurrentLoadoutIndex).IsEqualTo(1);
        await Assert.That(result.Loadouts[2].Hide[0]).IsTrue();
        await Assert.That(result.HideVisibleAccessory[0]).IsFalse();
        await Assert.That(result.HideMisc).IsEqualTo(1);
        await Assert.That(result.Armor[0].NetId).IsEqualTo(5);
        await Assert.That(result.Loadouts[2].Armor[0].NetId).IsEqualTo(3);
        await Assert.That(result.Loadouts[2].Dye[0].NetId).IsEqualTo(4);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task PortraitFollowsViewedLoadoutVanityDyesAndVisibility()
    {
        var editor = Load();
        int updates = 0;
        editor.PortraitChanged += () => updates++;
        editor.ShowArmorPreview = false;
        await Assert.That(PlayerOutfit.Resolve(editor).Head).IsNull();
        editor.ShowArmorPreview = true;
        await Assert.That(editor.IsModified).IsFalse();
        await Assert.That(updates).IsEqualTo(2);

        var head = WorldConfiguration.ArmorHeadItems.Values.First(i => i.Id > 0);
        var vanity = WorldConfiguration.ArmorHeadItems.Values.First(i => i.Id > 0 && i.Head != head.Head);
        var dye = editor.Dyes.First();
        editor.Equipment.Assign(new PlayerItem(head.Id, 1));
        editor.Equipment.AssignDye(new PlayerItem(dye.Id, 1));
        await Assert.That(PlayerOutfit.Resolve(editor).Head).IsEqualTo(head.Head);
        await Assert.That(PlayerOutfit.Resolve(editor).HeadDye).IsEqualTo(WorldConfiguration.DyeColorById[dye.Id].Color);
        editor.Equipment.SelectedIndex = 3;
        editor.Equipment.Assign(new PlayerItem(vanity.Id, 1));
        await Assert.That(PlayerOutfit.Resolve(editor).Head).IsEqualTo(vanity.Head);
        editor.Equipment.Slots[0].Visible = false;
        await Assert.That(PlayerOutfit.Resolve(editor).Head).IsNull();
        editor.Equipment.Slots[0].Visible = true;
        editor.LoadoutIndex = 0;
        await Assert.That(PlayerOutfit.Resolve(editor).Head).IsNull();
        editor.LoadoutIndex = 1;
        await Assert.That(PlayerOutfit.Resolve(editor).Head).IsEqualTo(vanity.Head);
        await Assert.That(updates >= 9).IsTrue();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task AppearanceAndEquipmentPickersUseSharedCatalogsAndWriteSelectedSlotOnly()
    {
        var editor = Load();
        var panel = new PlayerEditorPanel { DataContext = editor };
        var window = new Window { Width = 360, Height = 660, Content = panel };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            await Assert.That(editor.IsModified).IsFalse();
            await Assert.That(editor.HairStyles.Length).IsEqualTo(PlayerConstants.MaxHairStyles);
            await Assert.That(editor.SkinVariants.Length).IsEqualTo(10);
            panel.FindControl<ComboBox>("HairPicker")!.SelectedIndex = 9;
            panel.FindControl<ComboBox>("SkinPicker")!.SelectedIndex = 6;
            await Assert.That(editor.Player.Appearance.Hair).IsEqualTo(9);
            await Assert.That(editor.Player.Appearance.SkinVariant).IsEqualTo(6);
            var slots = panel.GetVisualDescendants().OfType<PlayerSlotsPanel>().ShouldHaveSingleItem();
            var list = slots.FindControl<ListBox>("SlotList")!;
            await Assert.That(list.SelectionMode).IsEqualTo(SelectionMode.Single);
            await Assert.That(editor.Equipment.Choices).IsSameReferenceAs(editor.Heads);
            list.SelectedIndex = 1;
            await Assert.That(editor.Equipment.Choices).IsSameReferenceAs(editor.Bodies);
            list.SelectedIndex = 5;
            await Assert.That(editor.Equipment.Choices).IsSameReferenceAs(editor.Legs);
            list.SelectedIndex = 6;
            await Assert.That(editor.Equipment.Choices).IsSameReferenceAs(editor.Accessories);
            editor.Equipment.Assign(new PlayerItem(editor.Accessories.First().Id, 1));
            var prefix = slots.FindControl<ComboBox>("PrefixPicker")!;
            prefix.SelectedIndex = 1;
            await Assert.That(editor.Equipment.Slots[6].Item.Prefix).IsEqualTo(editor.Prefixes[1].Id);
            list.SelectedIndex = 0;
            await Assert.That(editor.Equipment.Selected.Item.Prefix).IsEqualTo(0);
            await Assert.That(editor.Equipment.Slots[6].Item.Prefix).IsEqualTo(editor.Prefixes[1].Id);
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task InventoryCopiesAcrossAllBanksWithIndependentStacks()
    {
        var editor = Load();
        editor.Inventory.Copy();
        await Assert.That(editor.IsModified).IsFalse();
        editor.Inventory.Clear();
        await Assert.That(editor.IsModified).IsTrue();
        for (int i = 0; i < 4; i++)
        {
            editor.BankIndex = i;
            editor.Bank.Paste();
            await Assert.That(editor.Bank.Selected.Item.StackSize).IsEqualTo(33);
            await Assert.That(editor.Bank.Selected.Item.Favorited).IsFalse();
            editor.Bank.Selected.Item.StackSize = i + 1;
        }
        editor.SaveCopy(_copy);

        var result = PlayerFile.Load(_copy);
        await Assert.That(result.Inventory[0].NetId).IsEqualTo(0);
        await Assert.That(result.Bank1[0].StackSize).IsEqualTo(1);
        await Assert.That(result.Bank2[0].StackSize).IsEqualTo(2);
        await Assert.That(result.Bank3[0].StackSize).IsEqualTo(3);
        await Assert.That(result.Bank4[0].StackSize).IsEqualTo(4);
        await Assert.That(result.Bank4[0].Favorited).IsFalse();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments(true, false)]
    [Arguments(false, true)]
    public async Task InventoryAndVoidVaultPasteKeepDestinationFavoritesEvenForEmptySlots(
        bool sourceFavorite, bool destinationFavorite)
    {
        var editor = Load();
        editor.BankIndex = 3;
        var inventory = editor.Inventory;
        var vault = editor.Bank;
        inventory.Selected.Item.Favorited = sourceFavorite;
        inventory.Selected.Item.Prefix = 3;
        inventory.Copy();
        vault.Assign(new PlayerItem(1, 7, favorited: destinationFavorite));
        vault.Paste();
        vault.Selected.Item.NetId.ShouldBe(2);
        vault.Selected.Item.StackSize.ShouldBe(33);
        vault.Selected.Item.Prefix.ShouldBe((byte)3);
        vault.Selected.Item.Favorited.ShouldBe(destinationFavorite);

        // Copying an empty slot is different from having no clipboard yet.
        vault.Copy(vault.Slots[1]);
        inventory.Paste();
        inventory.Selected.Item.NetId.ShouldBe(0);
        inventory.Selected.Item.StackSize.ShouldBe(0);
        inventory.Selected.Item.Prefix.ShouldBe((byte)0);
        inventory.Selected.Item.Favorited.ShouldBe(sourceFavorite);
        editor.SaveCopy(_copy);
        var result = PlayerFile.Load(_copy);
        await Assert.That(result.Bank4[0].Favorited).IsEqualTo(destinationFavorite);
        await Assert.That(result.Inventory[0].Favorited).IsEqualTo(sourceFavorite);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task EquipmentAndDyeClipboardSurvivesInventoryCopyAndLoadoutChanges()
    {
        var editor = Load();
        var equipment = editor.Equipment;
        equipment.Assign(new PlayerItem(3, 1, 2, favorited: true));
        equipment.AssignDye(new PlayerItem(4, 1));
        equipment.Copy();
        equipment.Clear();
        editor.Inventory.Paste();
        editor.Inventory.Selected.Item.NetId.ShouldBe(2);
        editor.Inventory.Copy();
        editor.Inventory.Clear();

        editor.LoadoutIndex = 2;
        var target = editor.Equipment.Selected;
        target.Dye!.Favorited = true;
        editor.Equipment.Paste();
        target.Item.NetId.ShouldBe(3);
        target.Item.Prefix.ShouldBe((byte)2);
        target.Item.Favorited.ShouldBeFalse();
        target.Dye.NetId.ShouldBe(4);
        target.Dye.Favorited.ShouldBeTrue();

        editor.Equipment.Copy(editor.Equipment.Slots[1]);
        editor.Equipment.Paste();
        target.Item.NetId.ShouldBe(0);
        target.Dye.NetId.ShouldBe(0);
        target.Dye.Favorited.ShouldBeTrue();
        editor.Bank.Paste();
        await Assert.That(editor.Bank.Selected.Item.NetId).IsEqualTo(2);
        await Assert.That(editor.Bank.Selected.Item.StackSize).IsEqualTo(33);
    }

    public void Dispose()
    {
        File.Delete(_path);
        File.Delete(_copy);
    }
}
