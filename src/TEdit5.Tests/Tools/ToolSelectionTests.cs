using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Layout;
using Avalonia.VisualTree;
using TEdit.Editor;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit.Terraria.DataModel;
using TEdit5.Editor;
using TEdit5.ViewModels;
using TEdit5.Views.Tools;

namespace TEdit5.Tests.Tools;

public class ToolSelectionTests
{
    [Test, TestExecutor<HeadlessExecutor>]
    public async Task ActiveToolDrivesWpfContextAndUnavailableActionsPreserveTheSelectedTool()
    {
        var tools = new ToolSelectionViewModel([new ArrowTool(), new SelectTool(), new BrushTool()]);
        await Assert.That(tools.ActiveToolName).IsEqualTo("Arrow");
        await Assert.That(tools.ShowPaint).IsFalse();
        await Assert.That(tools.SelectTool("Selection")).IsTrue();
        await Assert.That(tools.ActiveToolName).IsEqualTo("Selection");
        tools.ActiveTool.ShouldBeOfType<SelectTool>();
        await Assert.That(tools.SelectTool("Brush")).IsTrue();
        await Assert.That(tools.ShowBrush).IsTrue();
        await Assert.That(tools.ShowPaint).IsTrue();
        await Assert.That(tools.SelectTool("Paste")).IsFalse();
        await Assert.That(tools.ActiveToolName).IsEqualTo("Brush");
        await Assert.That(tools.Tools).HasSingleItem(tool => tool.IsActive);
        await Assert.That(tools.Slots.Count).IsEqualTo(12);
        await Assert.That(tools.Slots.Count(slot => slot.IsAvailable)).IsEqualTo(3);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task LocalizedEnumLabelsAndPickerNamesComeFromTheSharedResources()
    {
        Type[] optionTypes = [typeof(PaintMode), typeof(BrushShape), typeof(BrickStyle), typeof(MaskMode),
            typeof(MaskPreset), typeof(LiquidLevelMaskMode), typeof(LiquidType), typeof(LiquidAmountMode),
            typeof(JunctionBoxMode), typeof(MorphMode), typeof(TrackMode), typeof(WireReplaceMode)];
        foreach (var type in optionTypes)
            foreach (Enum value in Enum.GetValues(type))
                await Assert.That(string.IsNullOrEmpty(ToolOptions.Label(value))).IsFalse();

        var tile = WorldConfiguration.TileBricks.First(t => t.Id == 1);
        var choice = MaterialChoice.Catalog(MaterialKind.Tile).Single(x => x.Id == 1);
        await Assert.That(choice.Name).IsEqualTo(tile.LocalizedName);
        await Assert.That(choice.Matches(tile.LocalizedName)).IsTrue();
        await Assert.That(choice.Matches("1")).IsTrue();
        await Assert.That(ToolOptions.Label(PaintMode.TileAndWall)).IsEqualTo(Language.PaintMode_TileAndWall);
    }

    [Test, MatrixDataSource, TestExecutor<HeadlessExecutor>]
    public void SelectionActionsKeepBrushTargetsAdjacentWhileScrolling([Matrix(640, 1024, 1100)] int width)
    {
        var selection = new Selection();
        var tools = new ToolSelectionViewModel([new BrushTool()]) { Selection = selection };
        tools.SelectTool("Brush");
        var context = new ContextStripView { DataContext = tools };
        var window = new Window { Content = context, Width = width, Height = 160 };
        window.Show();
        try
        {
            var scroll = context.FindControl<ScrollViewer>("StripScroll")!;
            var actions = context.FindControl<StackPanel>("SelectionTools")!;
            var groups = context.FindControl<PaintOptionsView>("PaintOptions")!.Content.ShouldBeOfType<StackPanel>();
            Border Target(MaterialKind kind) => groups.GetVisualDescendants().OfType<MaterialPicker>()
                .Single(p => p.Kind == kind).GetVisualAncestors().OfType<Border>().First(b => b.Parent == groups);
            var tile = Target(MaterialKind.Tile);
            var wall = Target(MaterialKind.Wall);
            selection.SetRectangle(new(1, 1), new(8, 8));
            window.UpdateLayout();
            actions.IsEffectivelyVisible.ShouldBeTrue();
            var pinned = actions.TranslatePoint(default, context)!.Value;
            scroll.Offset = new((scroll.Extent.Width - scroll.Viewport.Width) / 2, 0);
            window.UpdateLayout();
            scroll.Offset.X.ShouldBeGreaterThan(0);
            actions.TranslatePoint(default, context)!.Value.ShouldBe(pinned);
            (wall.Bounds.Left - tile.Bounds.Right).ShouldBe(groups.Spacing);
            tools.Deselect();
            window.UpdateLayout();
            actions.IsEffectivelyVisible.ShouldBeFalse();
            (wall.Bounds.Left - tile.Bounds.Right).ShouldBe(groups.Spacing);
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task ContextAndPaletteEditTheSamePickerAndSelection()
    {
        var selection = new Selection();
        var picker = new TilePicker { Tile = 1 };
        var tools = new ToolSelectionViewModel([new ArrowTool(), new BrushTool()], picker) { Selection = selection };
        var palette = new PaletteView();
        var context = new ContextStripView();
        var rail = new ToolSelectorView();
        var window = new Window
        {
            DataContext = tools,
            Content = new StackPanel { Children = { rail, context, palette } }
        };
        try
        {
            window.Show();
            var buttons = rail.GetVisualDescendants().OfType<Button>().ToArray();
            await Assert.That(buttons.Length).IsEqualTo(12);
            await Assert.That(buttons[0].IsEnabled).IsFalse();
            await Assert.That(buttons[5].IsEnabled).IsTrue();
            await Assert.That(buttons[5].Command).IsNotNull();
            buttons[5].Command!.Execute(buttons[5].CommandParameter);
            await Assert.That(buttons[5].Classes).Contains("active");
            var group = palette.GetVisualDescendants().OfType<StackPanel>().Single(x => x.Classes.Contains("groups"));
            await Assert.That(group.Orientation).IsEqualTo(Orientation.Vertical);
            var paint = context.GetLogicalDescendants().OfType<PaintOptionsView>().Single();
            await Assert.That(paint.IsVisible).IsTrue();
            var selectionTools = context.FindControl<StackPanel>("SelectionTools")!;
            await Assert.That(selectionTools.IsVisible).IsFalse();
            selection.SetRectangle(new(2, 3), new(4, 5));
            await Assert.That(selectionTools.IsVisible).IsTrue();
            tools.Deselect();
            await Assert.That(selectionTools.IsVisible).IsFalse();

            var mode = paint.GetLogicalDescendants().OfType<ToolOptions>().First();
            mode.SelectedItem = PaintMode.Wire;
            await Assert.That(picker.PaintMode).IsEqualTo(PaintMode.Wire);
            await Assert.That(tools.ShowWires).IsTrue();
            var targets = palette.GetVisualDescendants().OfType<TabbedMaterialPicker>().ToArray();
            await Assert.That(targets.Length).IsEqualTo(2);
            var tileList = targets.First(item => item.Kind == MaterialKind.Tile);
            var choices = tileList.GetVisualDescendants().OfType<ListBox>().ShouldHaveSingleItem();
            choices.SelectedItem = choices.Items.OfType<MaterialChoice>().Single(item => item.Id == 2);
            await Assert.That(picker.Tile).IsEqualTo(2);
            picker.Tile = 1;
            await Assert.That(choices.SelectedItem.ShouldBeOfType<MaterialChoice>().Id).IsEqualTo(1);
            mode.SelectedItem = PaintMode.TileAndWall;
            var target = paint.GetLogicalDescendants().OfType<MaterialPicker>().First();
            await Assert.That(target.SelectedId).IsEqualTo(1);
            picker.Tile = 2;
            await Assert.That(target.SelectedId).IsEqualTo(2);
            tools.MaskSettings.TileMaskMode = MaskMode.Match;
            tools.MaskSettings.TileMaskValue = 1;
            await Assert.That(tools.CanSwapTile).IsTrue();
            tools.SwapTile();
            await Assert.That(target.SelectedId).IsEqualTo(1);
            await Assert.That(tools.MaskSettings.TileMaskValue).IsEqualTo(2);
            tools.ClearMasks();
            await Assert.That(tools.CanSwapTile).IsFalse();
            var tabs = palette.GetLogicalDescendants().OfType<TabControl>().Single();
            tabs.SelectedIndex = 1;
            window.UpdateLayout();
            await Assert.That(palette.GetVisualDescendants().OfType<MaterialPicker>()).IsNotEmpty();
        }
        finally
        {
            window.Close();
        }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task ReplacementRequiresAMaskAndRespectsSelectionOperationAndHistory()
    {
        var tools = new ToolSelectionViewModel([]);
        var world = new World(32, 32, nameof(ToolSelectionTests), seed: 42) { Version = WorldConfiguration.CompatibleVersion, Tiles = new Tile[32, 32] };
        using var doc = new DocumentViewModel(world, tools, tools.TilePicker);
        tools.Document = doc;
        tools.Selection = doc.Selection;
        tools.TilePicker.TileStyleActive = false;
        tools.TilePicker.WallStyleActive = true;
        tools.TilePicker.Wall = 2;
        await Assert.That(await tools.ReplaceAsync(false)).IsFalse();
        world.Tiles[4, 4].Wall = 1;
        world.Tiles[5, 4].Wall = 1;
        tools.MaskSettings.WallMaskMode = MaskMode.Match;
        tools.MaskSettings.WallMaskValue = 1;
        await Assert.That(await tools.ReplaceAsync(true)).IsFalse();
        doc.Selection.SetRectangle(new(4, 4), new(4, 4));
        using (doc.TryBeginOperation(Language.palette_replace_all))
            await Assert.That(await tools.ReplaceAsync(true)).IsFalse();
        await Assert.That(doc.UndoManager.History).IsEmpty();
        await Assert.That(await tools.ReplaceAsync(true)).IsTrue();
        await Assert.That(world.Tiles[4, 4].Wall).IsEqualTo(2);
        await Assert.That(world.Tiles[5, 4].Wall).IsEqualTo(1);
        await Assert.That(doc.UndoManager.History.ShouldHaveSingleItem().Label).IsEqualTo(Language.palette_replace_selection);
        await Assert.That(doc.IsModified).IsTrue();
        doc.NavigateHistory(0);
        await Assert.That(world.Tiles[4, 4].Wall).IsEqualTo(1);
        await Assert.That(await tools.ReplaceAsync(false)).IsTrue();
        await Assert.That(world.Tiles[5, 4].Wall).IsEqualTo(2);
        await Assert.That(doc.UndoManager.History.ShouldHaveSingleItem().Label).IsEqualTo(Language.palette_replace_all);
        tools.Deselect();
        await Assert.That(doc.Selection.IsActive).IsFalse();
        doc.NavigateHistory(1);
        await Assert.That(doc.Selection.IsActive).IsTrue();
        tools.Document = null;
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task PointLabelsFollowOnlyTheCurrentWorld()
    {
        var tools = new ToolSelectionViewModel([]);
        var world = new World(32, 32, nameof(ToolSelectionTests), seed: 42);
        using var doc = new DocumentViewModel(world, tools, tools.TilePicker);
        tools.Document = doc;
        await Assert.That(tools.Points[0].Label).IsEqualTo(Language.tool_point_spawn);
        world.TeamBasedSpawnsSeed = true;
        var points = 2 + World.TeamNames.Length;
        await Assert.That(tools.Points.Count).IsEqualTo(points);
        world.NPCs.Add(new() { Name = "Guide", SpriteId = 22 });
        await Assert.That(tools.Points.Count).IsEqualTo(points + 1);
        await Assert.That(tools.Points.Last().Label).IsEqualTo(WorldConfiguration.NpcById[22].LocalizedName);
        tools.Document = null;
        world.NPCs.Clear();
        await Assert.That(tools.Points.Count).IsEqualTo(2);
    }
}
