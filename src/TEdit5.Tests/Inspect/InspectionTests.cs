using TEdit.Editor.Undo;
using TEdit.Editor.Session;
using TEdit.Editor.Edits;
using TEdit.Editor.Search;
using TUnit.Assertions.Enums;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using TEdit.Common.IO;
using TEdit.Geometry;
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

public class InspectionTests
{
    private static World CreateWorld(int width = 10, int height = 8) =>
        new(height, width, nameof(InspectionTests), 42) { Tiles = new Tile[width, height] };

    [Test]
    public async Task FindCountsAllMatchesButCapsDisplayedRows()
    {
        var world = CreateWorld(80, 80);
        var query = new WorldQuery([new(QueryCategory.Tiles, -1, Language.common_air)]);
        var result = query.Find(world, false);
        await Assert.That(result.Total).IsEqualTo(6400);
        await Assert.That(result.Rows.Count).IsEqualTo(1000);
        await Assert.That(query.Find(world, false, new RectangleInt32(2, 1, 3, 2)).Total).IsEqualTo(6);
    }

    [Test]
    public async Task FindIncludesChestsFramesAndEquipmentAndSortsDisplayedRows()
    {
        var world = CreateWorld();
        world.SpawnX = 0;
        world.SpawnY = 0;
        var chest = new Chest(6, 0);
        chest.Items[0] = new Item(1, 1);
        world.Chests.Add(chest);
        var frame = new TileEntity { PosX = 1, PosY = 0, EntityType = TileEntityType.ItemFrame, NetId = 1 };
        world.TileEntities.Add(frame);
        var doll = new TileEntity { PosX = 3, PosY = 0, EntityType = TileEntityType.DisplayDoll };
        doll.Dyes.Add(new TileEntityItem { Id = 1 });
        world.TileEntities.Add(doll);
        var query = new WorldQuery([new(QueryCategory.Items, 1, "1")]);
        var result = query.Find(world, true);
        await Assert.That(result.Rows.Select(row => row.X)).IsEquivalentTo([1, 3, 6], CollectionOrdering.Matching);
        foreach (var row in result.Rows) (row.Choice is { PreviewKind: "Item", PreviewId: 1 }).ShouldBeTrue();
        await Assert.That(result.Rows[0].Source).IsSameReferenceAs(frame);
        await Assert.That(result.Rows[2].Source).IsSameReferenceAs(chest);
        await Assert.That(query.Find(world, false, new RectangleInt32(5, 0, 3, 3)).Rows).HasSingleItem();
    }

    [Test]
    public async Task SpriteMatchesUseOneResultPerAnchorIncludingPartialSelections()
    {
        var world = CreateWorld();
        const ushort chest = 21;
        for (int x = 0; x < 2; x++)
        for (int y = 0; y < 2; y++)
            world.Tiles[2 + x, 2 + y] = new Tile { IsActive = true, Type = chest, U = (short)(x * 18), V = (short)(y * 18) };
        var query = new WorldQuery([new(QueryCategory.Sprites, chest, "21", new Vector2Short(0, 0))]);
        await Assert.That(query.CountMatches(world)).IsEqualTo(4);
        await Assert.That(query.Find(world, false).Rows).HasSingleItem();
        var fragment = query.Find(world, false, new RectangleInt32(3, 2, 1, 2)).Rows.ShouldHaveSingleItem();
        await Assert.That((fragment.X, fragment.Y)).IsEqualTo((2, 2));
        await Assert.That(fragment.Choice is { PreviewKind: "Tile", PreviewId: 21, U: 0, V: 0 }).IsTrue();
    }

    [Test]
    public async Task FilterChecksLayerUnionAndRequiresNonemptyLiquid()
    {
        var world = CreateWorld();
        world.Tiles[1, 1] = new Tile { Wall = 3, WireRed = true };
        world.Tiles[2, 1] = new Tile { LiquidType = LiquidType.Honey, LiquidAmount = 1 };
        world.Tiles[2, 2] = new Tile { LiquidType = LiquidType.Honey };
        world.Tiles[1, 2] = new Tile { IsActive = true, Type = 1 };
        world.Tiles[3, 2] = new Tile { WireRed = true };
        var query = new WorldQuery([
            new(QueryCategory.Tiles, 1, "1"), new(QueryCategory.Wires, 1, "1"),
            new(QueryCategory.Walls, 3, "3"), new(QueryCategory.Liquids, (int)LiquidType.Honey, "3")
        ]);
        await Assert.That(query.CountMatches(world)).IsEqualTo(4);
        await Assert.That(query.Matches(world, 2, 2)).IsFalse();
        await Assert.That(query.Find(world, false).Total).IsEqualTo(2);
    }

    [Test]
    public async Task PickerKeepsHiddenChecksAndSnapshotsUntilCleared()
    {
        var picker = new QueryPickerViewModel(filter: true) { Tab = 3 };
        picker.Rows[0].IsChecked = true;
        var snapshot = picker.Snapshot();
        picker.Search = Guid.NewGuid().ToString();
        await Assert.That(picker.Rows).IsEmpty();
        picker.Tab = 2;
        await Assert.That(picker.Count).IsEqualTo(1);
        picker.Clear();
        await Assert.That(picker.Count).IsEqualTo(0);
        var world = CreateWorld();
        world.Tiles[0, 0].WireRed = true;
        await Assert.That(snapshot.Matches(world, 0, 0)).IsTrue();
        await Assert.That(picker.Snapshot().Matches(world, 0, 0)).IsFalse();
    }

    [Test]
    public async Task NbtEditTargetsTheSelectedCompoundWithDuplicateKeys()
    {
        var world = CreateWorld();
        var first = new TagCompound { ["value"] = (short)5 };
        var second = new TagCompound { ["value"] = (short)5 };
        world.TwldData = new TwldData { RawTag = new TagCompound { ["entries"] = new List<TagCompound> { first, second } } };
        var vm = new NbtExplorerViewModel(world);
        var roots = vm.Load("");
        roots[0].IsExpanded = true;
        roots[0].Children[1].IsExpanded = true;
        var node = roots[0].Children[1].Children[0];
        var parent = vm.EditableParent(roots, node);
        await Assert.That(parent).IsSameReferenceAs(second);
        await Assert.That(NbtExplorerViewModel.Apply(parent!, node, "100000")).IsFalse();
        await Assert.That(NbtExplorerViewModel.Apply(parent!, node, "11")).IsTrue();
        await Assert.That(first["value"]).IsEqualTo((short)5);
        await Assert.That(second["value"]).IsEqualTo((short)11);
    }

    [Test]
    public async Task SpriteBrowserUsesSharedFramesAndIsolatesAutomaticAndManualVariantSelection()
    {
        var tile = new TileProperty
        {
            Id = 21, Name = "First", IsFramed = true,
            Frames = [new() { Name = "Red", UV = new(18, 36), Size = new(1, 2) }, new() { Name = "Blue" }],
            BiomeVariants = [new() { Name = "First" }, new() { Name = "Second" }]
        };
        var mod = new TileProperty { Id = WorldConfiguration.TileCount + 1, Name = "Example:Mod", IsFramed = true };
        var vm = new SpriteBrowserViewModel([tile, mod]);
        await Assert.That(vm.Sheets.Length).IsEqualTo(2);
        await Assert.That(vm.Styles).IsEmpty();
        vm.Filter = "red";
        vm.SelectedStyle = vm.Styles.ShouldHaveSingleItem();
        await Assert.That(vm.SelectedSheet!.Tile).IsEqualTo(21);
        await Assert.That(vm.SelectedStyle.UV).IsEqualTo(new Vector2Short(18, 36));
        vm.SetAutoBiome(1);
        await Assert.That(vm.SelectedBiomeIndex).IsEqualTo(1);
        vm.AutoBiome = false;
        vm.SelectedBiomeIndex = 0;
        await Assert.That(vm.SelectedBiomeIndex).IsEqualTo(0);
        vm.AutoBiome = true;
        await Assert.That(vm.SelectedBiomeIndex).IsEqualTo(1);
        vm.Clear();
        await Assert.That(vm.SelectedSheet).IsNull();
        await Assert.That(vm.SelectedStyle).IsNull();
        vm.Vanilla = true;
        await Assert.That(vm.Sheets.ShouldHaveSingleItem().Tile).IsEqualTo(21);
        vm.Mods = true;
        await Assert.That(vm.Vanilla).IsFalse();
        await Assert.That(vm.Sheets.ShouldHaveSingleItem().Tile).IsEqualTo(mod.Id);
    }

    [Test]
    public async Task ObjectDraftIsIsolatedUntilSaveAndRejectsRemovedObjects()
    {
        var world = CreateWorld();
        var chest = new Chest(1, 1, "a");
        world.Chests.Add(chest);
        var modded = new Item { ModName = "Example", ModItemName = "Item", StackSize = 1 };
        chest.Items[1] = modded;
        using var session = new EditorSession(world, new(), new TemporaryUndoStorage());
        var draft = new ObjectDraft(world, ObjectTarget.From(chest)) { Text = "b" };
        draft.Slots[0].Change(item => item.NetId = 1);
        await Assert.That(chest.Name).IsEqualTo("a");
        await Assert.That(chest.Items[0].NetId).IsEqualTo(0);
        await Assert.That(draft.Commit(session)).IsTrue();
        await Assert.That(chest.Name).IsEqualTo("b");
        await Assert.That(chest.Items[0].NetId).IsEqualTo(1);
        await Assert.That(chest.Items[1]).IsSameReferenceAs(modded);
        world.Chests.Clear();
        draft.Text = "c";
        await Assert.That(draft.Commit(session)).IsFalse();
        await Assert.That(chest.Name).IsEqualTo("b");
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task SpriteSelectionInTheViewUsesTheDocumentStyleAndClearResetsBothLists()
    {
        var tools = new ToolSelectionViewModel([]);
        using var document = new DocumentViewModel(CreateWorld(), tools, tools.TilePicker);
        var editor = InspectPanelFactory.Create(SidebarTab.Sprites, document);
        var window = new Window { Width = 390, Height = 680, Content = editor };
        try
        {
            window.Show();
            var vm = document.Inspection.Sprites!;
            var lists = editor.GetVisualDescendants().OfType<ListBox>().ToArray();
            var sheets = lists.Single(list => list.ItemsSource is SpriteSheet[]);
            var styles = lists.Single(list => list.ItemsSource is SpriteItem[]);
            sheets.SelectedItem = vm.Sheets.First(sheet => sheet.Styles.Count > 1);
            window.UpdateLayout();
            await Assert.That(vm.SelectedSheet).IsNotNull();
            await Assert.That(vm.SelectedStyle).IsNotNull();
            await Assert.That(styles.ItemCount > 1).IsTrue();
            styles.SelectedIndex = 1;
            await Assert.That(vm.SelectedStyle).IsSameReferenceAs(vm.Styles[1]);
            var clear = window.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, Language.common_clear));
            clear.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Assert.That(vm.SelectedStyle).IsNull();
            await Assert.That(vm.SelectedSheet).IsNull();
            await Assert.That(styles.ItemCount).IsEqualTo(0);
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments(200)]
    [Arguments(360)]
    [Arguments(380)]
    public async Task QueryPanelsKeepPreviewsAndSearchActionsWithinSidebar(int width)
    {
        var world = CreateWorld();
        world.Tiles[1, 1] = new Tile { IsActive = true, Type = 1 };
        var tools = new ToolSelectionViewModel([]);
        using var document = new DocumentViewModel(world, tools, tools.TilePicker);
        document.Inspection.Results = new WorldQuery([new(QueryCategory.Tiles, 1, "1")]).Find(world, false);
        var window = new Window { Width = width, Height = 760 };
        try
        {
            window.Show();
            foreach (var id in new[] { SidebarTab.Find, SidebarTab.Filter })
            {
                var panel = InspectPanelFactory.Create(id, document);
                window.Content = panel;
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var picker = panel.GetVisualDescendants().OfType<QueryPicker>().Single();
                var first = picker.GetVisualDescendants().OfType<TilePreview>().First(p => p.IsVisible);
                var row = first.DataContext.ShouldBeOfType<QueryRow>();
                await Assert.That(first.Id).IsEqualTo(row.Choice.Id);
                await Assert.That(first.Kind).IsEqualTo(id == SidebarTab.Find ? "Item" : "Tile");
                await Assert.That(picker.FindControl<TextBox>("SearchBox")!.Bounds.Width > 70).IsTrue();
                foreach (var name in new[] { "SelectAll", "DeselectAll" })
                {
                    var button = picker.FindControl<Button>(name)!;
                    var left = button.TranslatePoint(default, window)!.Value.X;
                    await Assert.That(left).IsBetween(0, width - button.Bounds.Width);
                }
                if (id == SidebarTab.Find)
                    await Assert.That(panel.GetVisualDescendants().OfType<TilePreview>()).Contains(preview => preview.DataContext is WorldMatch && preview.Kind == "Tile" && preview.Id == 1);
            }
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task FilterPickerShowsVisibleRowsAtShortWindowHeightAndKeepsChecksWhenTabsChange()
    {
        var tools = new ToolSelectionViewModel([]);
        using var document = new DocumentViewModel(CreateWorld(), tools, tools.TilePicker);
        var editor = InspectPanelFactory.Create(SidebarTab.Filter, document);
        var window = new Window { Width = 380, Height = 305, Content = editor };
        try
        {
            window.Show();
            window.UpdateLayout();
            var picker = editor.GetVisualDescendants().OfType<QueryPicker>().Single();
            var vm = picker.DataContext.ShouldBeOfType<QueryPickerViewModel>();
            var lists = picker.GetVisualDescendants().OfType<ListBox>().ToArray();
            var tabs = lists.Single(list => list.ItemsSource is string[]);
            var rows = lists.Single(list => list.ItemsSource is QueryRow[]);
            await Assert.That(rows.Bounds.Height > 22).IsTrue();
            var first = rows.GetVisualDescendants().OfType<CheckBox>().First();
            first.IsChecked = true;
            await Assert.That(vm.Count).IsEqualTo(1);
            tabs.SelectedIndex = 3;
            await Assert.That(rows.ItemCount).IsEqualTo(4);
            await Assert.That(vm.Count).IsEqualTo(1);
            var all = picker.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, Language.menu_filter_tab_check_all));
            all.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Assert.That(vm.Count).IsEqualTo(5);
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task NbtEditorAppliesOnlyAValidPrimitive()
    {
        var world = CreateWorld();
        world.TwldData = new TwldData { RawTag = new TagCompound { ["counter"] = (byte)1 } };
        var tools = new ToolSelectionViewModel([]);
        using var document = new DocumentViewModel(world, tools, tools.TilePicker);
        var editor = new NbtExplorer { Document = document };
        var window = new Window { Width = 400, Height = 620, Content = editor };
        try
        {
            window.Show();
            var tree = editor.FindControl<TreeView>("Tree")!;
            tree.SelectedItem = tree.Items[0];
            var value = editor.FindControl<TextBox>("Value")!;
            var apply = window.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, Language.common_apply));
            value.Text = "256";
            apply.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Assert.That(document.IsModified).IsFalse();
            await Assert.That(world.TwldData.RawTag["counter"]).IsEqualTo((byte)1);
            value.Text = "12";
            apply.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Assert.That(document.IsModified).IsTrue();
            await Assert.That(world.TwldData.RawTag["counter"]).IsEqualTo((byte)12);
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task AllInspectorPanelsAttachAndObjectEditorCommitsToTheActiveDocument()
    {
        var world = CreateWorld();
        world.TwldData = new TwldData { RawTag = new TagCompound { ["counter"] = 1 } };
        var sign = new Sign(1, 2, "a");
        world.Signs.Add(sign);
        world.TileEntities.Add(new TileEntity { EntityType = TileEntityType.LogicSensor, Id = 5 });
        var tools = new ToolSelectionViewModel([]);
        using var document = new DocumentViewModel(world, tools, tools.TilePicker);
        var window = new Window { Width = 400, Height = 720 };
        try
        {
            window.Show();
            foreach (var id in new[] { SidebarTab.Analysis, SidebarTab.Find, SidebarTab.Filter, SidebarTab.TileEntities,
                SidebarTab.NbtExplorer, SidebarTab.Sprites, SidebarTab.SpecialTiles })
            {
                window.Content = InspectPanelFactory.Create(id, document);
                window.UpdateLayout();
                await Assert.That(window.GetVisualDescendants().OfType<Button>()).IsNotEmpty();
            }
            await Assert.That(document.Inspection.TrySelectAt(world, 1, 2)).IsTrue();
            window.UpdateLayout();
            var text = window.GetVisualDescendants().OfType<TextBox>().Single(box => box.AcceptsReturn);
            text.Text = "b";
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            await Assert.That(sign.Text).IsEqualTo("a");
            var save = window.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, Language.specialtile_button_save));
            save.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Assert.That(sign.Text).IsEqualTo("b");
            await Assert.That(document.IsModified).IsTrue();
        }
        finally { window.Close(); }
    }
}
