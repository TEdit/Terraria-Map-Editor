using Avalonia.Controls;
using Avalonia.Headless.XUnit;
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
    [AvaloniaFact]
    public void ActiveToolDrivesWpfContextAndUnavailableActionsPreserveTheSelectedTool()
    {
        var tools = new ToolSelectionViewModel([new ArrowTool(), new SelectTool(), new BrushTool()]);
        Assert.Equal("Arrow", tools.ActiveToolName);
        Assert.False(tools.ShowPaint);
        Assert.True(tools.SelectTool("Selection"));
        Assert.Equal("Selection", tools.ActiveToolName);
        Assert.IsType<SelectTool>(tools.ActiveTool);
        Assert.True(tools.SelectTool("Brush"));
        Assert.True(tools.ShowBrush);
        Assert.True(tools.ShowPaint);
        Assert.False(tools.SelectTool("Paste"));
        Assert.Equal("Brush", tools.ActiveToolName);
        Assert.Single(tools.Tools, tool => tool.IsActive);
        Assert.Equal(11, tools.Slots.Count);
        Assert.Equal(3, tools.Slots.Count(slot => slot.IsAvailable));
    }

    [AvaloniaFact]
    public void LocalizedEnumLabelsAndPickerNamesComeFromTheSharedResources()
    {
        Type[] optionTypes = [typeof(PaintMode), typeof(BrushShape), typeof(BrickStyle), typeof(MaskMode),
            typeof(MaskPreset), typeof(LiquidLevelMaskMode), typeof(LiquidType), typeof(LiquidAmountMode),
            typeof(JunctionBoxMode), typeof(MorphMode), typeof(TrackMode), typeof(WireReplaceMode)];
        foreach (var type in optionTypes)
            foreach (Enum value in Enum.GetValues(type))
                Assert.False(string.IsNullOrEmpty(ToolOptions.Label(value)));

        var tile = WorldConfiguration.TileBricks.First(t => t.Id == 1);
        var choice = MaterialChoice.Catalog(MaterialKind.Tile).Single(x => x.Id == 1);
        Assert.Equal(tile.LocalizedName, choice.Name);
        Assert.True(choice.Matches(tile.LocalizedName));
        Assert.True(choice.Matches("1"));
        Assert.Equal(Language.PaintMode_TileAndWall, ToolOptions.Label(PaintMode.TileAndWall));
    }

    [AvaloniaFact]
    public void ContextAndPaletteEditTheSamePickerAndSelection()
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
            Assert.Equal(11, buttons.Length);
            Assert.False(buttons[0].IsEnabled);
            Assert.True(buttons[5].IsEnabled);
            Assert.NotNull(buttons[5].Command);
            buttons[5].Command!.Execute(buttons[5].CommandParameter);
            Assert.Contains("active", buttons[5].Classes);
            var group = palette.GetVisualDescendants().OfType<StackPanel>().Single(x => x.Classes.Contains("groups"));
            Assert.Equal(Orientation.Vertical, group.Orientation);
            var paint = context.GetLogicalDescendants().OfType<PaintOptionsView>().Single();
            Assert.True(paint.IsVisible);
            var selectionTools = context.FindControl<StackPanel>("SelectionTools")!;
            Assert.False(selectionTools.IsVisible);
            selection.SetRectangle(new(2, 3), new(4, 5));
            Assert.True(selectionTools.IsVisible);
            tools.Deselect();
            Assert.False(selectionTools.IsVisible);

            var mode = paint.GetLogicalDescendants().OfType<ToolOptions>().First();
            mode.SelectedItem = PaintMode.Wire;
            Assert.Equal(PaintMode.Wire, picker.PaintMode);
            Assert.True(tools.ShowWires);
            var targets = palette.GetVisualDescendants().OfType<TabbedMaterialPicker>().ToArray();
            Assert.Equal(2, targets.Length);
            var tileList = targets.First(item => item.Kind == MaterialKind.Tile);
            var choices = Assert.Single(tileList.GetVisualDescendants().OfType<ListBox>());
            choices.SelectedItem = choices.Items.OfType<MaterialChoice>().Single(item => item.Id == 2);
            Assert.Equal(2, picker.Tile);
            picker.Tile = 1;
            Assert.Equal(1, Assert.IsType<MaterialChoice>(choices.SelectedItem).Id);
            mode.SelectedItem = PaintMode.TileAndWall;
            var target = paint.GetLogicalDescendants().OfType<MaterialPicker>().First();
            Assert.Equal(1, target.SelectedId);
            picker.Tile = 2;
            Assert.Equal(2, target.SelectedId);
            tools.MaskSettings.TileMaskMode = MaskMode.Match;
            tools.MaskSettings.TileMaskValue = 1;
            Assert.True(tools.CanSwapTile);
            tools.SwapTile();
            Assert.Equal(1, target.SelectedId);
            Assert.Equal(2, tools.MaskSettings.TileMaskValue);
            tools.ClearMasks();
            Assert.False(tools.CanSwapTile);
            var tabs = palette.GetLogicalDescendants().OfType<TabControl>().Single();
            tabs.SelectedIndex = 1;
            window.UpdateLayout();
            Assert.NotEmpty(palette.GetVisualDescendants().OfType<MaterialPicker>());
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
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
        Assert.False(await tools.ReplaceAsync(false));
        world.Tiles[4, 4].Wall = 1;
        world.Tiles[5, 4].Wall = 1;
        tools.MaskSettings.WallMaskMode = MaskMode.Match;
        tools.MaskSettings.WallMaskValue = 1;
        Assert.False(await tools.ReplaceAsync(true));
        doc.Selection.SetRectangle(new(4, 4), new(4, 4));
        using (doc.TryBeginOperation(Language.palette_replace_all))
            Assert.False(await tools.ReplaceAsync(true));
        Assert.Empty(doc.UndoManager.History);
        Assert.True(await tools.ReplaceAsync(true));
        Assert.Equal(2, world.Tiles[4, 4].Wall);
        Assert.Equal(1, world.Tiles[5, 4].Wall);
        Assert.Equal(Language.palette_replace_selection, Assert.Single(doc.UndoManager.History).Label);
        Assert.True(doc.IsModified);
        doc.NavigateHistory(0);
        Assert.Equal(1, world.Tiles[4, 4].Wall);
        Assert.True(await tools.ReplaceAsync(false));
        Assert.Equal(2, world.Tiles[5, 4].Wall);
        Assert.Equal(Language.palette_replace_all, Assert.Single(doc.UndoManager.History).Label);
        tools.Deselect();
        Assert.False(doc.Selection.IsActive);
        doc.NavigateHistory(1);
        Assert.True(doc.Selection.IsActive);
        tools.Document = null;
    }

    [AvaloniaFact]
    public void PointLabelsFollowOnlyTheCurrentWorld()
    {
        var tools = new ToolSelectionViewModel([]);
        var world = new World(32, 32, nameof(ToolSelectionTests), seed: 42);
        using var doc = new DocumentViewModel(world, tools, tools.TilePicker);
        tools.Document = doc;
        Assert.Equal(Language.tool_point_spawn, tools.Points[0].Label);
        world.TeamBasedSpawnsSeed = true;
        var points = 2 + World.TeamNames.Length;
        Assert.Equal(points, tools.Points.Count);
        world.NPCs.Add(new() { Name = "Guide", SpriteId = 22 });
        Assert.Equal(points + 1, tools.Points.Count);
        Assert.Equal(WorldConfiguration.NpcById[22].LocalizedName, tools.Points.Last().Label);
        tools.Document = null;
        world.NPCs.Clear();
        Assert.Equal(2, tools.Points.Count);
    }
}
