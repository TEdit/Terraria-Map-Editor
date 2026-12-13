using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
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

    [AvaloniaFact]
    public void ListSelectionFollowsVisibleChestWithoutResettingTheCachedDraft()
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
            Assert.Same(second, doc.Inspection.SelectedObject);
            var input = editor.GetVisualDescendants().OfType<TextBox>().Single(t => t.Text == "Second");
            input.Text = "Unsaved";
            sidebar.Click(SidebarTab.SpecialTiles);
            window.UpdateLayout();
            Assert.True(sidebar.IsCollapsed);
            Assert.Null(doc.Inspection.SelectedObject);
            sidebar.Click(SidebarTab.SpecialTiles);
            window.UpdateLayout();
            Assert.False(sidebar.IsCollapsed);
            Assert.Same(second, doc.Inspection.SelectedObject);
            Assert.Contains(input, editor.GetVisualDescendants());
            Assert.Equal("Unsaved", input.Text);
            targets.SelectedIndex = -1;
            Assert.Null(doc.Inspection.SelectedObject);
            Assert.Equal("Second", second.Name);
            Assert.False(doc.IsModified);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ClipboardShortcutsAndBulkActionsChangeOnlySelectedChestDraftSlots()
    {
        using var doc = Document();
        var editor = InspectPanelFactory.Create(SidebarTab.SpecialTiles, doc);
        var window = new Window { Width = 350, Height = 650, Content = editor };
        try
        {
            window.Show();
            window.UpdateLayout();
            var buttons = editor.GetVisualDescendants().OfType<Button>();
            Assert.DoesNotContain(buttons, b => AutomationProperties.GetName(b) == Language.nbt_explorer_title);
            var list = editor.GetVisualDescendants().OfType<ListBox>().Single(l => l.ItemsSource is List<SlotDraft>);
            var slots = (List<SlotDraft>)list.ItemsSource!;
            void KeyPress(Key key, KeyModifiers modifiers = KeyModifiers.Control)
            {
                var args = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers };
                list.RaiseEvent(args);
                Assert.True(args.Handled);
            }
            void Click(string name) => buttons.First(b => Equals(AutomationProperties.GetName(b), name) ||
                Equals(b.Content, name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            Assert.Equal(SelectionMode.Multiple, list.SelectionMode);
            KeyPress(Key.C);
            list.SelectedIndex = 1;
            list.SelectedItems!.Add(slots[3]);
            KeyPress(Key.V);
            Assert.Equal(3, slots[1].Item.Prefix);
            Assert.Equal(3, slots[3].Item.Prefix);
            Assert.NotSame(slots[1].Item, slots[3].Item);
            Assert.Equal(0, slots[2].Item.NetId);
            KeyPress(Key.X, KeyModifiers.Meta);
            Assert.Equal(0, slots[1].Item.NetId);
            Assert.Equal(2, slots[3].Item.NetId);
            window.UpdateLayout();
            Click(Language.menu_edit_paste);
            Assert.Equal(3, slots[1].Item.Prefix);
            Click(Language.chest_max_stack);
            Assert.Equal(WorldConfiguration.ItemLookupTable[2].MaxStackSize, slots[1].Item.StackSize);
            Assert.Equal(slots[1].Item.StackSize, slots[3].Item.StackSize);
            Assert.Equal(2, slots[0].Item.StackSize);
            Assert.False(doc.IsModified);
            Assert.Equal(0, doc.World.Chests[0].Items[1].NetId);
            KeyPress(Key.A);
            Assert.Equal(slots.Count, list.SelectedItems.Count);
            Click(Language.specialtile_button_save);
            Assert.Equal(3, doc.World.Chests[0].Items[1].Prefix);
            Assert.Equal(0, doc.World.Chests[0].Items[2].NetId);
            Assert.True(doc.IsModified);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ViewNbtExpandsTheMatchingEntityInACachedPanel()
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
            Assert.Same(explorer, window.Content);
            var tree = explorer.FindControl<TreeView>("Tree")!;
            var node = Assert.IsType<NbtNodeViewModel>(tree.SelectedItem);
            Assert.Equal(NbtEntityKind.Chest, node.EntityKind);
            Assert.Equal((3, 4), (node.CoordX, node.CoordY));
            Assert.Null(doc.Inspection.PendingNbtTarget);
            Assert.Contains(tree.GetVisualDescendants().OfType<TreeViewItem>(),
                item => item.IsSelected && item.DataContext == node && item.IsEffectivelyVisible);
            explorer.FindControl<Button>("Open")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Same(editor, window.Content);
            Assert.False(doc.IsModified);
        }
        finally { window.Close(); }
    }
}
