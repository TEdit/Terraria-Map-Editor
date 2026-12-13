using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TEdit.Common.IO;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit.Terraria.TModLoader;
using TEdit.ViewModel;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Inspect;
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
