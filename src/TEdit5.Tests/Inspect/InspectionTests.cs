using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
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

    [Fact]
    public void FindCountsAllMatchesButCapsDisplayedRows()
    {
        var world = CreateWorld(80, 80);
        var query = new WorldQuery([new(QueryCategory.Tiles, -1, Language.common_air)]);
        var result = query.Find(world, false);
        Assert.Equal(6400, result.Total);
        Assert.Equal(1000, result.Rows.Count);
        Assert.Equal(6, query.Find(world, false, new RectangleInt32(2, 1, 3, 2)).Total);
    }

    [Fact]
    public void FindIncludesChestsFramesAndEquipmentAndSortsDisplayedRows()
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
        Assert.Equal([1, 3, 6], result.Rows.Select(row => row.X));
        Assert.All(result.Rows, row => Assert.True(row.Choice is { PreviewKind: "Item", PreviewId: 1 }));
        Assert.Same(frame, result.Rows[0].Source);
        Assert.Same(chest, result.Rows[2].Source);
        Assert.Single(query.Find(world, false, new RectangleInt32(5, 0, 3, 3)).Rows);
    }

    [Fact]
    public void SpriteMatchesUseOneResultPerAnchorIncludingPartialSelections()
    {
        var world = CreateWorld();
        const ushort chest = 21;
        for (int x = 0; x < 2; x++)
        for (int y = 0; y < 2; y++)
            world.Tiles[2 + x, 2 + y] = new Tile { IsActive = true, Type = chest, U = (short)(x * 18), V = (short)(y * 18) };
        var query = new WorldQuery([new(QueryCategory.Sprites, chest, "21", new Vector2Short(0, 0))]);
        Assert.Equal(4, query.CountMatches(world));
        Assert.Single(query.Find(world, false).Rows);
        var fragment = Assert.Single(query.Find(world, false, new RectangleInt32(3, 2, 1, 2)).Rows);
        Assert.Equal((2, 2), (fragment.X, fragment.Y));
        Assert.True(fragment.Choice is { PreviewKind: "Tile", PreviewId: 21, U: 0, V: 0 });
    }

    [Fact]
    public void FilterChecksLayerUnionAndRequiresNonemptyLiquid()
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
        Assert.Equal(4, query.CountMatches(world));
        Assert.False(query.Matches(world, 2, 2));
        Assert.Equal(2, query.Find(world, false).Total);
    }

    [Fact]
    public void PickerKeepsHiddenChecksAndSnapshotsUntilCleared()
    {
        var picker = new QueryPickerViewModel(filter: true) { Tab = 3 };
        picker.Rows[0].IsChecked = true;
        var snapshot = picker.Snapshot();
        picker.Search = Guid.NewGuid().ToString();
        Assert.Empty(picker.Rows);
        picker.Tab = 2;
        Assert.Equal(1, picker.Count);
        picker.Clear();
        Assert.Equal(0, picker.Count);
        var world = CreateWorld();
        world.Tiles[0, 0].WireRed = true;
        Assert.True(snapshot.Matches(world, 0, 0));
        Assert.False(picker.Snapshot().Matches(world, 0, 0));
    }

    [Fact]
    public void NbtEditTargetsTheSelectedCompoundWithDuplicateKeys()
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
        Assert.Same(second, parent);
        Assert.False(NbtExplorerViewModel.Apply(parent!, node, "100000"));
        Assert.True(NbtExplorerViewModel.Apply(parent!, node, "11"));
        Assert.Equal((short)5, first["value"]);
        Assert.Equal((short)11, second["value"]);
    }

    [Fact]
    public void SpriteBrowserUsesSharedFramesAndIsolatesAutomaticAndManualVariantSelection()
    {
        var tile = new TileProperty
        {
            Id = 21, Name = "First", IsFramed = true,
            Frames = [new() { Name = "Red", UV = new(18, 36), Size = new(1, 2) }, new() { Name = "Blue" }],
            BiomeVariants = [new() { Name = "First" }, new() { Name = "Second" }]
        };
        var mod = new TileProperty { Id = WorldConfiguration.TileCount + 1, Name = "Example:Mod", IsFramed = true };
        var vm = new SpriteBrowserViewModel([tile, mod]);
        Assert.Equal(2, vm.Sheets.Length);
        Assert.Empty(vm.Styles);
        vm.Filter = "red";
        vm.SelectedStyle = Assert.Single(vm.Styles);
        Assert.Equal(21, vm.SelectedSheet!.Tile);
        Assert.Equal(new Vector2Short(18, 36), vm.SelectedStyle.UV);
        vm.SetAutoBiome(1);
        Assert.Equal(1, vm.SelectedBiomeIndex);
        vm.AutoBiome = false;
        vm.SelectedBiomeIndex = 0;
        Assert.Equal(0, vm.SelectedBiomeIndex);
        vm.AutoBiome = true;
        Assert.Equal(1, vm.SelectedBiomeIndex);
        vm.Clear();
        Assert.Null(vm.SelectedSheet);
        Assert.Null(vm.SelectedStyle);
        vm.Vanilla = true;
        Assert.Equal(21, Assert.Single(vm.Sheets).Tile);
        vm.Mods = true;
        Assert.False(vm.Vanilla);
        Assert.Equal(mod.Id, Assert.Single(vm.Sheets).Tile);
    }

    [Fact]
    public void ObjectDraftIsIsolatedUntilSaveAndRejectsRemovedObjects()
    {
        var world = CreateWorld();
        var chest = new Chest(1, 1, "a");
        world.Chests.Add(chest);
        var modded = new Item { ModName = "Example", ModItemName = "Item", StackSize = 1 };
        chest.Items[1] = modded;
        var draft = new ObjectDraft(world, ObjectTarget.From(chest)) { Text = "b" };
        draft.Slots[0].Change(item => item.NetId = 1);
        Assert.Equal("a", chest.Name);
        Assert.Equal(0, chest.Items[0].NetId);
        Assert.True(draft.Save(world));
        Assert.Equal("b", chest.Name);
        Assert.Equal(1, chest.Items[0].NetId);
        Assert.Same(modded, chest.Items[1]);
        world.Chests.Clear();
        draft.Text = "c";
        Assert.False(draft.Save(world));
        Assert.Equal("b", chest.Name);
    }

    [AvaloniaFact]
    public void SpriteSelectionInTheViewUsesTheDocumentStyleAndClearResetsBothLists()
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
            Assert.NotNull(vm.SelectedSheet);
            Assert.NotNull(vm.SelectedStyle);
            Assert.True(styles.ItemCount > 1);
            styles.SelectedIndex = 1;
            Assert.Same(vm.Styles[1], vm.SelectedStyle);
            var clear = window.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, Language.common_clear));
            clear.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Assert.Null(vm.SelectedStyle);
            Assert.Null(vm.SelectedSheet);
            Assert.Equal(0, styles.ItemCount);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(200)]
    [InlineData(360)]
    [InlineData(380)]
    public void QueryPanelsKeepPreviewsAndSearchActionsWithinSidebar(int width)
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
                var row = Assert.IsType<QueryRow>(first.DataContext);
                Assert.Equal(row.Choice.Id, first.Id);
                Assert.Equal(id == SidebarTab.Find ? "Item" : "Tile", first.Kind);
                Assert.True(picker.FindControl<TextBox>("SearchBox")!.Bounds.Width > 70);
                foreach (var name in new[] { "SelectAll", "DeselectAll" })
                {
                    var button = picker.FindControl<Button>(name)!;
                    var left = button.TranslatePoint(default, window)!.Value.X;
                    Assert.InRange(left, 0, width - button.Bounds.Width);
                }
                if (id == SidebarTab.Find)
                    Assert.Contains(panel.GetVisualDescendants().OfType<TilePreview>(),
                        preview => preview.DataContext is WorldMatch && preview.Kind == "Tile" && preview.Id == 1);
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void FilterPickerShowsVisibleRowsAtShortWindowHeightAndKeepsChecksWhenTabsChange()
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
            var vm = Assert.IsType<QueryPickerViewModel>(picker.DataContext);
            var lists = picker.GetVisualDescendants().OfType<ListBox>().ToArray();
            var tabs = lists.Single(list => list.ItemsSource is string[]);
            var rows = lists.Single(list => list.ItemsSource is QueryRow[]);
            Assert.True(rows.Bounds.Height > 22);
            var first = rows.GetVisualDescendants().OfType<CheckBox>().First();
            first.IsChecked = true;
            Assert.Equal(1, vm.Count);
            tabs.SelectedIndex = 3;
            Assert.Equal(4, rows.ItemCount);
            Assert.Equal(1, vm.Count);
            var all = picker.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, Language.menu_filter_tab_check_all));
            all.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(5, vm.Count);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void NbtEditorAppliesOnlyAValidPrimitive()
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
            Assert.False(document.IsModified);
            Assert.Equal((byte)1, world.TwldData.RawTag["counter"]);
            value.Text = "12";
            apply.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Assert.True(document.IsModified);
            Assert.Equal((byte)12, world.TwldData.RawTag["counter"]);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void AllInspectorPanelsAttachAndObjectEditorCommitsToTheActiveDocument()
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
                Assert.NotEmpty(window.GetVisualDescendants().OfType<Button>());
            }
            Assert.True(document.Inspection.TrySelectAt(world, 1, 2));
            window.UpdateLayout();
            var text = window.GetVisualDescendants().OfType<TextBox>().Single(box => box.AcceptsReturn);
            text.Text = "b";
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.Equal("a", sign.Text);
            var save = window.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, Language.specialtile_button_save));
            save.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Assert.Equal("b", sign.Text);
            Assert.True(document.IsModified);
        }
        finally { window.Close(); }
    }
}
