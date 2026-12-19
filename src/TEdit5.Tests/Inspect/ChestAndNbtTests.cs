using TEdit.Editor.Edits;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TEdit.Common.IO;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit.Terraria.Objects;
using TEdit.Terraria.TModLoader;
using TEdit.ViewModel;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Inspect;
using TEdit5.Views;
using TEdit5.Views.Inspect;

namespace TEdit5.Tests.Inspect;

public class ChestAndNbtTests
{
    private static DocumentViewModel Document()
    {
        var tools = new ToolSelectionViewModel([]);
        var world = new World(10, 12, nameof(ChestAndNbtTests)) { Tiles = new Tile[12, 10] };
        var chest = new Chest(3, 4);
        chest.Items[0] = new Item(2, 2, 3);
        world.Chests.Add(chest);
        var doc = new DocumentViewModel(world, tools, tools.TilePicker);
        doc.Inspection.OpenObject(chest);
        return doc;
    }

    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments(358, 280)]
    [Arguments(392, 740)]
    public void ChestWheelMovesOnlyThePointedListAndKeepsTheDraftInPlace(int width, int height)
    {
        using var doc = Document();
        doc.SetFocusHandler((_, _) => { });
        doc.World.Chests[0].Name = "Treasures";
        for (int i = 0; i < 8; i++) doc.World.Chests.Add(new Chest(5, i));
        var sign = new Sign(6, 7, string.Join('\n', Enumerable.Repeat("line", 64)));
        doc.World.Signs.Add(sign);
        var editor = InspectPanelFactory.Create(SidebarTab.SpecialTiles, doc);
        var window = new Window { Width = width, Height = height, Content = editor };
        try
        {
            window.Show();
            void Arrange()
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }
            Arrange();
            var lists = editor.GetVisualDescendants().OfType<ListBox>();
            var list = lists.Single(l => l.ItemsSource is List<SlotDraft>);
            var targets = lists.Single(l => l.ItemsSource is ObjectTarget[]);
            var scroll = list.GetVisualDescendants().OfType<ScrollViewer>().First();
            var targetScroll = targets.GetVisualDescendants().OfType<ScrollViewer>().First();
            var name = editor.GetVisualDescendants().OfType<TextBox>().Single(t => t.Text == "Treasures");
            var picker = editor.GetVisualDescendants().OfType<SlotPicker<ItemProperty>>().Single();
            var buttons = editor.GetVisualDescendants().OfType<Button>();
            var save = buttons.Single(b => Equals(b.Content, Language.specialtile_button_save));
            var cancel = buttons.Single(b => Equals(b.Content, Language.specialtile_button_cancel));
            name.Focus();
            name.Text = "Pending";
            Arrange();
            var fields = name.GetVisualAncestors().OfType<ScrollViewer>().Last();
            fields.Extent.Height.ShouldBeLessThanOrEqualTo(fields.Viewport.Height);
            var controls = new Control[] { name, picker, list, save, cancel };
            var points = controls.Select(c => c.TranslatePoint(default, window)!.Value).ToArray();
            scroll.Viewport.Height.ShouldBeGreaterThanOrEqualTo(30);
            void Wheel(Control over, int delta)
            {
                var point = over.TranslatePoint(new Point(10, 10), window)!.Value;
                window.MouseMove(point);
                window.MouseWheel(point, new Vector(0, delta));
                Arrange();
                controls.Select(c => c.TranslatePoint(default, window)!.Value).ShouldBe(points);
                fields.Offset.Y.ShouldBe(0);
                name.IsFocused.ShouldBeTrue();
                name.Text.ShouldBe("Pending");
                list.SelectedIndex.ShouldBe(0);
            }
            Wheel(list, -2);
            scroll.Offset.Y.ShouldBeGreaterThan(0);
            targetScroll.Offset.Y.ShouldBe(0);
            var inventoryOffset = scroll.Offset;
            Wheel(targets, -1);
            targetScroll.Offset.Y.ShouldBeGreaterThan(0);
            scroll.Offset.ShouldBe(inventoryOffset);
            Wheel(targets, -100);
            Wheel(targets, -1);
            scroll.Offset.ShouldBe(inventoryOffset);
            var targetOffset = targetScroll.Offset;
            Wheel(list, -100);
            Wheel(list, -1);
            targetScroll.Offset.ShouldBe(targetOffset);
            var last = list.ContainerFromIndex(list.ItemCount - 1).ShouldNotBeNull();
            last.TranslatePoint(default, scroll)!.Value.Y.ShouldBeInRange(0, scroll.Viewport.Height - last.Bounds.Height);
            Wheel(list, 100);
            Wheel(list, 1);
            scroll.Offset.Y.ShouldBe(0);
            targetScroll.Offset.ShouldBe(targetOffset);
            Wheel(picker, -1);
            scroll.Offset.Y.ShouldBe(0);
            targetScroll.Offset.ShouldBe(targetOffset);
            Wheel(targets, 100);
            Wheel(targets, 1);
            targetScroll.Offset.Y.ShouldBe(0);
            doc.World.Chests[0].Name.ShouldBe("Treasures");

            doc.Inspection.OpenObject(sign);
            Arrange();
            var text = editor.GetVisualDescendants().OfType<TextBox>().Single(t => t.AcceptsReturn);
            text.Bounds.Height.ShouldBeGreaterThan(80);
            text.GetVisualAncestors().OfType<ScrollViewer>().Any(s => s.Extent.Height > s.Viewport.Height).ShouldBeFalse();
            text.GetVisualDescendants().OfType<ScrollViewer>().Any(s => s.Extent.Height > s.Viewport.Height).ShouldBeTrue();
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments(358, 280)]
    [Arguments(392, 740)]
    public async Task SlotPickerShowsTheSamePreviewWhenClosedAndBrowsing(int width, int height)
    {
        using var doc = Document();
        var editor = InspectPanelFactory.Create(SidebarTab.SpecialTiles, doc);
        var window = new Window { Width = width, Height = height, Content = editor };
        try
        {
            window.Show();
            window.UpdateLayout();
            var picker = editor.GetVisualDescendants().OfType<SlotPicker<ItemProperty>>().Single();
            var flyout = picker.Flyout.ShouldBeOfType<Flyout>();
            var body = flyout.Content.ShouldBeOfType<DockPanel>();
            var choices = body.Children.OfType<ListBox>().Single();
            var point = picker.TranslatePoint(new Point(12, 10), window)!.Value;
            void Click(Point p)
            {
                window.MouseMove(p);
                window.MouseDown(p, MouseButton.Left);
                window.MouseUp(p, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }
            Click(point);
            flyout.IsOpen.ShouldBeTrue();
            var selected = choices.ContainerFromIndex(choices.SelectedIndex).ShouldNotBeNull();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            foreach (var view in new Control[] { picker, selected })
            {
                var preview = view.GetVisualDescendants().OfType<TilePreview>().Single();
                preview.Id.ShouldBe(2);
                while (preview.Source == null) await Task.Delay(10, timeout.Token);
                var row = preview.Parent.ShouldBeOfType<Grid>();
                row.Background!.Opacity.ShouldBe(.3);
                row.Children.OfType<TextBlock>().Select(label => label.Text)
                    .ShouldBe(new[] { WorldConfiguration.ItemLookupTable[2].LocalizedName, "[2]" });
            }
            var next = choices.ContainerFromIndex(0).ShouldNotBeNull();
            Click(next.TranslatePoint(new Point(12, 12), window)!.Value);
            flyout.IsOpen.ShouldBeFalse();
            picker.GetVisualDescendants().OfType<TilePreview>().Single().Id.ShouldBe(1);
            doc.World.Chests[0].Items[0].NetId.ShouldBe(2);
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void ItemSearchChangesTheDraftOnlyOnCommit()
    {
        using var doc = Document();
        var editor = InspectPanelFactory.Create(SidebarTab.SpecialTiles, doc);
        var window = new Window { Width = 358, Height = 280, Content = editor };
        try
        {
            window.Show();
            window.UpdateLayout();
            var picker = editor.GetVisualDescendants().OfType<SlotPicker<ItemProperty>>().Single();
            var flyout = picker.Flyout.ShouldBeOfType<Flyout>();
            var body = flyout.Content.ShouldBeOfType<DockPanel>();
            var list = body.Children.OfType<ListBox>().Single();
            var text = body.Children.OfType<TextBox>().Single();
            void Open()
            {
                picker.Focus();
                flyout.ShowAt(picker);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                text.IsFocused.ShouldBeTrue();
            }
            var slots = editor.GetVisualDescendants().OfType<ListBox>()
                .Select(list => list.ItemsSource).OfType<List<SlotDraft>>().Single();
            void Press(PhysicalKey key)
            {
                window.KeyPressQwerty(key, RawInputModifiers.None);
                window.KeyReleaseQwerty(key, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }
            Open();
            list.SelectedItem.ShouldBeOfType<ItemProperty>().Id.ShouldBe(2);
            window.KeyTextInput(WorldConfiguration.ItemLookupTable[3].LocalizedName);
            Dispatcher.UIThread.RunJobs();
            flyout.IsOpen.ShouldBeTrue();
            Press(PhysicalKey.Escape);
            flyout.IsOpen.ShouldBeFalse();
            slots[0].Item.NetId.ShouldBe(2);
            Open();
            window.KeyTextInput("1");
            Dispatcher.UIThread.RunJobs();
            Press(PhysicalKey.ArrowDown);
            slots[0].Item.NetId.ShouldBe(2);
            slots[0].Item.Prefix.ShouldBe((byte)3);
            Press(PhysicalKey.Enter);
            slots[0].Item.NetId.ShouldBe(1);
            flyout.IsOpen.ShouldBeFalse();
            doc.World.Chests[0].Items[0].NetId.ShouldBe(2);
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task ListSelectionFollowsVisibleChestWithoutResettingTheCachedDraft()
    {
        using var doc = Document();
        var second = new Chest(6, 4) { Name = "Second" };
        doc.World.Chests.Add(second);
        var sidebar = new SidebarViewModel(new TEdit5.Services.EditorPreferences());
        sidebar.SetWorld(doc);
        sidebar.Open(SidebarTab.SpecialTiles);
        var editor = new TEdit5.Views.ActivityBar { DataContext = sidebar };
        var window = new Window { Width = 470, Height = 720, Content = editor };
        try
        {
            window.Show();
            window.UpdateLayout();
            var targets = editor.GetVisualDescendants().OfType<ListBox>().Single(l => l.ItemsSource is ObjectTarget[]);
            targets.SelectedIndex = 1;
            window.UpdateLayout();
            await Assert.That(doc.Inspection.SelectedObject).IsSameReferenceAs(second);
            var input = editor.GetVisualDescendants().OfType<TextBox>().Single(t => t.Text == "Second");
            input.Text = "Unsaved";
            sidebar.Click(SidebarTab.SpecialTiles);
            window.UpdateLayout();
            await Assert.That(sidebar.IsCollapsed).IsTrue();
            await Assert.That(doc.Inspection.SelectedObject).IsNull();
            sidebar.Click(SidebarTab.SpecialTiles);
            window.UpdateLayout();
            await Assert.That(sidebar.IsCollapsed).IsFalse();
            await Assert.That(doc.Inspection.SelectedObject).IsSameReferenceAs(second);
            await Assert.That(editor.GetVisualDescendants()).Contains(input);
            await Assert.That(input.Text).IsEqualTo("Unsaved");
            targets.SelectedIndex = -1;
            await Assert.That(doc.Inspection.SelectedObject).IsNull();
            await Assert.That(second.Name).IsEqualTo("Second");
            await Assert.That(doc.IsModified).IsFalse();
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void ChestHeaderPasteAndMaxOnlyCommitSelectedSlots()
    {
        using var doc = Document();
        var chest = doc.World.Chests[0];
        for (int i = 1; i < chest.Items.Count; i++) chest.Items[i] = new Item(1, i + 2);
        var panel = InspectPanelFactory.Create(SidebarTab.SpecialTiles, doc);
        var window = new Window { Width = 368, Height = 620, Content = panel };
        try
        {
            window.Show();
            window.UpdateLayout();
            var list = panel.GetVisualDescendants().OfType<ListBox>().Single(l => l.ItemsSource is List<SlotDraft>);
            var buttons = panel.GetVisualDescendants().OfType<Button>();
            var paste = buttons.Single(b => AutomationProperties.GetName(b) == Language.menu_pasteall);
            var max = buttons.Single(b => b.Parent == paste.Parent && AutomationProperties.GetName(b) == Language.chest_max_stack);
            void Click(Control control, RawInputModifiers modifiers = RawInputModifiers.None)
            {
                var point = control.TranslatePoint(new Point(10, 10), window)!.Value;
                window.MouseMove(point);
                window.MouseDown(point, MouseButton.Left, modifiers);
                window.MouseUp(point, MouseButton.Left, modifiers);
                window.UpdateLayout();
            }
            Click(buttons.Single(b => AutomationProperties.GetName(b) == Language.menu_copyfirstitem));
            Click(list.ContainerFromIndex(1)!);
            Click(list.ContainerFromIndex(2)!, RawInputModifiers.Control);
            list.SelectedItems!.Count.ShouldBe(2);
            Click(paste);
            Click(max);
            chest.Items[1].NetId.ShouldBe(3);
            Click(buttons.Single(b => Equals(b.Content, Language.specialtile_button_save)));
            foreach (int i in new[] { 1, 2 })
            {
                chest.Items[i].NetId.ShouldBe(2);
                chest.Items[i].Prefix.ShouldBe((byte)3);
                chest.Items[i].StackSize.ShouldBe(WorldConfiguration.ItemLookupTable[2].MaxStackSize);
            }
            chest.Items[0].StackSize.ShouldBe(2);
            for (int i = 3; i < chest.Items.Count; i++)
            {
                chest.Items[i].NetId.ShouldBe(i + 2);
                chest.Items[i].StackSize.ShouldBe(1);
            }
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void FilteredChestDraftsStaySeparateUntilSavedOrCancelled()
    {
        using var doc = Document();
        var first = doc.World.Chests[0];
        first.Name = "Treasure";
        var second = new Chest(6, 4, "Supplies");
        doc.World.Chests.Add(second);
        var panel = InspectPanelFactory.Create(SidebarTab.SpecialTiles, doc);
        var window = new Window { Width = 368, Height = 620, Content = panel };
        try
        {
            window.Show();
            window.UpdateLayout();
            var search = panel.GetVisualDescendants().OfType<TextBox>().Single(t => t.PlaceholderText == Language.picker_search_placeholder);
            var targets = panel.GetVisualDescendants().OfType<ListBox>().Single(l => l.ItemsSource is ObjectTarget[]);
            TextBox Name() => panel.GetVisualDescendants().OfType<TextBox>().Single(t =>
                AutomationProperties.GetName(t) == Language.specialtile_label_chestname);
            List<SlotDraft> Slots() => panel.GetVisualDescendants().OfType<ListBox>().Select(l =>
                l.ItemsSource).OfType<List<SlotDraft>>().Single();
            void Filter(string value)
            {
                search.Text = value;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }
            void Select(int index)
            {
                targets.SelectedIndex = index;
                window.UpdateLayout();
            }
            void Click(string label)
            {
                panel.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, label))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();
            }
            Name().Text = "First draft";
            Slots()[1].Replace(new Item(3, 2));
            Filter("Supplies");
            targets.SelectedIndex.ShouldBe(-1);
            doc.Inspection.SelectedObject.ShouldBeNull();
            Filter("");
            Select(0);
            Name().Text.ShouldBe("First draft");
            Slots()[1].Item.StackSize.ShouldBe(3);
            Select(1);
            Name().Text.ShouldBe("Supplies");
            Name().Text = "Second draft";
            Select(0);
            Name().Text.ShouldBe("First draft");
            doc.IsModified.ShouldBeFalse();
            Click(Language.specialtile_button_cancel);
            Filter("Supplies");
            Filter("");
            Select(0);
            Name().Text.ShouldBe("Treasure");
            Slots()[1].Item.NetId.ShouldBe(0);
            Select(1);
            Name().Text.ShouldBe("Second draft");
            Click(Language.specialtile_button_save);
            second.Name.ShouldBe("Second draft");
            first.Name.ShouldBe("Treasure");
            first.Items[1].NetId.ShouldBe(0);
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void SignEnterStopsAtTenDisplayedLinesWithoutTruncatingExistingText()
    {
        using var doc = Document();
        var sign = new Sign { X = 6, Y = 4, Text = string.Join("\n", Enumerable.Range(1, 12)) };
        doc.World.Signs.Add(sign);
        doc.Inspection.OpenObject(sign);
        var panel = InspectPanelFactory.Create(SidebarTab.SpecialTiles, doc);
        var window = new Window { Width = 368, Height = 620, Content = panel };
        try
        {
            window.Show();
            window.UpdateLayout();
            var input = panel.GetVisualDescendants().OfType<TextBox>().Single(t => t.AcceptsReturn);
            input.Focus();
            void Enter()
            {
                input.CaretIndex = input.Text!.Length;
                window.UpdateLayout();
                window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                window.UpdateLayout();
            }
            Enter();
            input.Text.ShouldBe(sign.Text);
            input.Text = string.Join("\n", Enumerable.Range(1, 9));
            Enter();
            input.GetLineCount().ShouldBe(10);
            var ten = input.Text;
            Enter();
            input.Text.ShouldBe(ten);
            input.Text = string.Join(" ", Enumerable.Repeat("wrapped", 120));
            window.UpdateLayout();
            input.GetLineCount().ShouldBeGreaterThan(10);
            var wrapped = input.Text;
            Enter();
            input.Text.ShouldBe(wrapped);
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task ClipboardShortcutsAndBulkActionsChangeOnlySelectedChestDraftSlots()
    {
        using var doc = Document();
        var editor = InspectPanelFactory.Create(SidebarTab.SpecialTiles, doc);
        var window = new Window { Width = 350, Height = 650, Content = editor };
        try
        {
            window.Show();
            window.UpdateLayout();
            var buttons = editor.GetVisualDescendants().OfType<Button>();
            await Assert.That(buttons).DoesNotContain(b => AutomationProperties.GetName(b) == Language.nbt_explorer_title);
            var list = editor.GetVisualDescendants().OfType<ListBox>().Single(l => l.ItemsSource is List<SlotDraft>);
            var slots = (List<SlotDraft>)list.ItemsSource!;
            void KeyPress(Key key, KeyModifiers modifiers = KeyModifiers.Control)
            {
                var args = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers };
                list.RaiseEvent(args);
                args.Handled.ShouldBeTrue();
            }
            void Click(string name) => buttons.First(b => Equals(AutomationProperties.GetName(b), name) ||
                Equals(b.Content, name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            await Assert.That(list.SelectionMode).IsEqualTo(SelectionMode.Multiple);
            KeyPress(Key.C);
            list.SelectedIndex = 1;
            list.SelectedItems!.Add(slots[3]);
            KeyPress(Key.V);
            await Assert.That(slots[1].Item.Prefix).IsEqualTo(3);
            await Assert.That(slots[3].Item.Prefix).IsEqualTo(3);
            await Assert.That(slots[3].Item).IsNotSameReferenceAs(slots[1].Item);
            await Assert.That(slots[2].Item.NetId).IsEqualTo(0);
            KeyPress(Key.X, KeyModifiers.Meta);
            await Assert.That(slots[1].Item.NetId).IsEqualTo(0);
            await Assert.That(slots[3].Item.NetId).IsEqualTo(2);
            window.UpdateLayout();
            Click(Language.menu_edit_paste);
            await Assert.That(slots[1].Item.Prefix).IsEqualTo(3);
            Click(Language.chest_max_stack);
            await Assert.That(slots[1].Item.StackSize).IsEqualTo(WorldConfiguration.ItemLookupTable[2].MaxStackSize);
            await Assert.That(slots[3].Item.StackSize).IsEqualTo(slots[1].Item.StackSize);
            await Assert.That(slots[0].Item.StackSize).IsEqualTo(2);
            await Assert.That(doc.IsModified).IsFalse();
            await Assert.That(doc.World.Chests[0].Items[1].NetId).IsEqualTo(0);
            KeyPress(Key.A);
            await Assert.That(list.SelectedItems.Count).IsEqualTo(slots.Count);
            Click(Language.specialtile_button_save);
            await Assert.That(doc.World.Chests[0].Items[1].Prefix).IsEqualTo(3);
            await Assert.That(doc.World.Chests[0].Items[2].NetId).IsEqualTo(0);
            await Assert.That(doc.IsModified).IsTrue();
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task ViewNbtExpandsTheMatchingEntityInACachedPanel()
    {
        using var doc = Document();
        var entries = Enumerable.Range(0, 350).Select(i => new TagCompound
            { ["x"] = i, ["y"] = 4, ["text"] = "sign" }).ToList();
        entries.Add(new TagCompound { ["x"] = 3, ["y"] = 4, ["items"] = new List<TagCompound>() });
        doc.World.TwldData = new TwldData { RawTag = new TagCompound { ["entities"] = entries } };
        var editor = InspectPanelFactory.Create(SidebarTab.SpecialTiles, doc);
        var explorer = new NbtExplorer { Document = doc };
        var window = new Window { Width = 350, Height = 600, Content = explorer };
        doc.PanelRequested += id => window.Content = id == SidebarTab.NbtExplorer ? explorer : editor;
        try
        {
            window.Show();
            explorer.FindControl<TextBox>("Search")!.Text = "other";
            window.Content = editor;
            window.UpdateLayout();
            editor.GetVisualDescendants().OfType<Button>()
                .Single(b => AutomationProperties.GetName(b) == Language.nbt_explorer_title)
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            await Assert.That(window.Content).IsSameReferenceAs(explorer);
            var tree = explorer.FindControl<TreeView>("Tree")!;
            var node = tree.SelectedItem.ShouldBeOfType<NbtNodeViewModel>();
            await Assert.That(node.EntityKind).IsEqualTo(NbtEntityKind.Chest);
            await Assert.That((node.CoordX, node.CoordY)).IsEqualTo((3, 4));
            await Assert.That(doc.Inspection.PendingNbtTarget).IsNull();
            await Assert.That(tree.GetVisualDescendants().OfType<TreeViewItem>()).Contains(item => item.IsSelected && item.DataContext == node && item.IsEffectivelyVisible);
            explorer.FindControl<Button>("Open")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Assert.That(window.Content).IsSameReferenceAs(editor);
            await Assert.That(doc.IsModified).IsFalse();
        }
        finally { window.Close(); }
    }
}
