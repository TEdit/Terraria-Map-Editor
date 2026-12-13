using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using System.Text.Json;
using TEdit.Editor;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit.Terraria.DataModel;
using TEdit.ViewModel;
using TEdit5.Editor;
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit5.Views;

namespace TEdit5.Tests.Tools;

public class DocumentToolTests
{
    private static MainWindowViewModel WindowModel()
    {
        var tools = new ToolSelectionViewModel([new ArrowTool(), new SelectTool(), new PencilTool(),
            new BrushTool(), new PickerTool(), new PointTool(), new PasteTool(), new HammerTool(),
            new FillTool(), new SpriteTool(), new MorphTool()]);
        var world = new World(40, 32, nameof(DocumentToolTests), 42)
        {
            Version = WorldConfiguration.CompatibleVersion,
            Tiles = new Tile[32, 40]
        };
        var model = new MainWindowViewModel(new DocumentService(), tools);
        model.ReplaceDocument(new(world, tools, tools.TilePicker));
        return model;
    }

    [AvaloniaFact]
    public void FloodStopsAtDisconnectedWallsAndSelectionEdgesAndUndoesAsOneEdit()
    {
        using var model = WindowModel();
        var doc = model.SelectedDocument!;
        var tools = model.ToolSelection;
        tools.TilePicker.TileStyleActive = false;
        tools.TilePicker.WallStyleActive = true;
        tools.TilePicker.Wall = 2;
        tools.SelectTool("Fill");
        var fill = Assert.IsType<FillTool>(tools.ActiveTool);
        doc.Selection.SetRectangle(new(0, 0), new(6, 3));
        for (int y = 0; y <= 3; y++) doc.World.Tiles[4, y].Wall = 1;
        fill.Start(doc.WorldEditor, new(8, 0), true, false);
        fill.Finish();
        Assert.Empty(doc.UndoManager.History);
        fill.Start(doc.WorldEditor, new(0, 0), true, false);
        fill.Finish();
        Assert.Equal(2, doc.World.Tiles[3, 3].Wall);
        Assert.Equal(1, doc.World.Tiles[4, 2].Wall);
        Assert.Equal(0, doc.World.Tiles[5, 3].Wall);
        Assert.Equal(0, doc.World.Tiles[2, 4].Wall);
        Assert.Equal(Language.tool_fill_title, Assert.Single(doc.UndoManager.History).Label);
        doc.NavigateHistory(0);
        Assert.Equal(0, doc.World.Tiles[0, 0].Wall);
        Assert.Equal(0, doc.World.Tiles[3, 3].Wall);
        doc.WorldEditor.SetPixel(3, 3);
        Assert.Equal(2, doc.World.Tiles[3, 3].Wall);
    }

    [AvaloniaFact]
    public void LiquidFloodRespectsSolidTilesAndLiquidBoundaries()
    {
        using var model = WindowModel();
        var doc = model.SelectedDocument!;
        var tools = model.ToolSelection;
        tools.TilePicker.PaintMode = PaintMode.Liquid;
        tools.TilePicker.LiquidType = LiquidType.Water;
        tools.SelectTool("Fill");
        var fill = Assert.IsType<FillTool>(tools.ActiveTool);
        doc.Selection.SetRectangle(new(1, 3), new(5, 3));
        doc.World.Tiles[2, 3] = new Tile { Type = 1, IsActive = true };
        doc.World.Tiles[4, 3] = new Tile { LiquidType = LiquidType.Honey, LiquidAmount = 100 };
        fill.Start(doc.WorldEditor, new(3, 3), true, false);
        fill.Finish();
        Assert.Equal(255, doc.World.Tiles[3, 3].LiquidAmount);
        Assert.Equal(0, doc.World.Tiles[1, 3].LiquidAmount);
        Assert.Equal(100, doc.World.Tiles[4, 3].LiquidAmount);
        Assert.Equal(0, doc.World.Tiles[5, 3].LiquidAmount);
    }

    [AvaloniaFact]
    public void HammerAppliesTheSharedSlopeRulesOnlyToTheSelectedTile()
    {
        using var model = WindowModel();
        var doc = model.SelectedDocument!;
        var tools = model.ToolSelection;
        tools.SelectTool("Hammer");
        var hammer = Assert.IsType<HammerTool>(tools.ActiveTool);
        doc.Selection.SetRectangle(new(7, 7), new(7, 7));
        doc.World.Tiles[7, 7] = doc.World.Tiles[6, 7] = doc.World.Tiles[7, 8] =
            new Tile { Type = 1, IsActive = true };
        hammer.Start(doc.WorldEditor, new(7, 7), true, false);
        hammer.Finish();
        Assert.Equal(BrickStyle.SlopeTopRight, doc.World.Tiles[7, 7].BrickStyle);
        Assert.Equal(BrickStyle.Full, doc.World.Tiles[6, 7].BrickStyle);
        doc.NavigateHistory(0);
        Assert.Equal(BrickStyle.Full, doc.World.Tiles[7, 7].BrickStyle);
    }

    [AvaloniaFact]
    public void SpriteRequiresTheWholeFootprintAndRestoresChestAndActuatorOnRedo()
    {
        using var model = WindowModel();
        var doc = model.SelectedDocument!;
        var tools = model.ToolSelection;
        tools.TilePicker.ExtrasActive = true;
        tools.TilePicker.Actuator = true;
        var browser = doc.Inspection.GetSprites(doc);
        browser.SelectedStyle = new() { Tile = 21, SizeTiles = new(2, 2), SizePixelsInterval = new(18, 18) };
        var sprite = Assert.IsType<SpriteTool>(tools.ActiveTool);
        doc.Selection.SetRectangle(new(1, 1), new(8, 8));
        sprite.Start(doc.WorldEditor, new(8, 8), true, false);
        sprite.Finish();
        Assert.Empty(doc.World.Chests);
        Assert.Empty(doc.UndoManager.History);
        sprite.Start(doc.WorldEditor, new(4, 5), true, false);
        sprite.Drag(doc.WorldEditor, new(6, 6), true, false);
        sprite.Finish();
        Assert.Single(doc.World.Chests);
        Assert.Equal(21, doc.World.Tiles[5, 6].Type);
        Assert.Equal(18, doc.World.Tiles[5, 6].V);
        Assert.True(doc.World.Tiles[5, 6].Actuator);
        doc.NavigateHistory(0);
        Assert.Empty(doc.World.Chests);
        Assert.False(doc.World.Tiles[5, 6].IsActive);
        doc.NavigateHistory(1);
        Assert.Single(doc.World.Chests);
        Assert.True(doc.World.Tiles[5, 6].Actuator);
    }

    [AvaloniaFact]
    public void MorphPurifiesStoneHonorsExclusionsAndUndoes()
    {
        using var model = WindowModel();
        var doc = model.SelectedDocument!;
        var tools = model.ToolSelection;
        tools.SelectTool("Morph");
        tools.Morph.EnableMoss = false;
        tools.Morph.ExcludedTiles.Add(WorldConfiguration.GetTileProperties(25));
        var morph = Assert.IsType<MorphTool>(tools.ActiveTool);
        doc.World.Tiles[4, 5] = new Tile { Type = 25, IsActive = true };
        doc.World.Tiles[5, 5] = new Tile { Type = 203, IsActive = true };
        morph.Start(doc.WorldEditor, new(4, 5), true, false);
        morph.Drag(doc.WorldEditor, new(5, 5), true, false);
        morph.Finish();
        Assert.Equal(25, doc.World.Tiles[4, 5].Type);
        Assert.Equal(1, doc.World.Tiles[5, 5].Type);
        doc.NavigateHistory(0);
        Assert.Equal(203, doc.World.Tiles[5, 5].Type);
    }

    [AvaloniaFact]
    public void FramedMorphUsesDocumentSheetsEvenWhenTheSpriteBrowserIsFiltered()
    {
        using var model = WindowModel();
        var doc = model.SelectedDocument!;
        var tools = model.ToolSelection;
        var browser = doc.Inspection.GetSprites(doc);
        var altar = browser.AllSheets.Single(s => s.Tile == 26).Default;
        SpritePlacer.Place(altar, 7, 7, doc.World);
        browser.Filter = nameof(FramedMorphUsesDocumentSheetsEvenWhenTheSpriteBrowserIsFiltered);
        Assert.Empty(browser.Sheets);
        tools.Brush.Width = tools.Brush.Height = 1;
        tools.Morph.Mode = MorphMode.GenerateBiome;
        tools.Morph.TargetBiome = "Hallow";
        tools.SelectTool("Morph");
        var morph = Assert.IsType<MorphTool>(tools.ActiveTool);
        doc.Selection.SetRectangle(new(7, 7), new(7, 7));
        morph.Start(doc.WorldEditor, new(7, 7), true, false);
        morph.Finish();
        Assert.Equal(26, doc.World.Tiles[7, 7].Type);
        doc.Selection.IsActive = false;
        morph.Start(doc.WorldEditor, new(7, 7), true, false);
        morph.Finish();
        Assert.Equal(133, doc.World.Tiles[7, 7].Type);
        Assert.Equal(133, doc.World.Tiles[9, 8].Type);
        doc.NavigateHistory(0);
        Assert.Equal(26, doc.World.Tiles[7, 7].Type);
        Assert.Equal(26, doc.World.Tiles[9, 8].Type);
        Assert.Equal(36, doc.World.Tiles[9, 8].U);
    }

    [AvaloniaFact]
    public void AltTraceFollowsOnlyTheChosenNetworkAndNeverPaints()
    {
        using var model = WindowModel();
        var doc = model.SelectedDocument!;
        var tools = model.ToolSelection;
        tools.SelectTool("Brush");
        tools.TilePicker.RedWireActive = false;
        tools.TilePicker.BlueWireActive = true;
        doc.World.Tiles[4, 4].WireRed = doc.World.Tiles[4, 5].WireRed = true;
        doc.World.Tiles[4, 4].WireBlue = doc.World.Tiles[5, 4].WireBlue = true;
        var brush = Assert.IsType<BrushTool>(tools.ActiveTool);
        brush.Start(doc.WorldEditor, new(4, 4), true, false, KeyModifiers.Alt);
        brush.Drag(doc.WorldEditor, new(7, 7), true, false);
        brush.Finish();
        Assert.True(tools.WireTraceHighlight!.SetEquals([new(4, 4), new(5, 4)]));
        Assert.Equal(2, tools.WireTraceColor);
        Assert.Empty(doc.UndoManager.History);
        tools.SelectTool("Arrow");
        Assert.Null(tools.WireTraceHighlight);
        var arrow = Assert.IsType<ArrowTool>(tools.ActiveTool);
        arrow.Start(doc.WorldEditor, new(4, 5), false, true);
        Assert.Null(tools.WireTraceHighlight);
        arrow.Finish(doc.WorldEditor, new(4, 5));
        Assert.Equal(1, tools.WireTraceColor);
    }

    [AvaloniaFact]
    public void ControlAndShiftAdjustSelectionCornersWithUndo()
    {
        using var model = WindowModel();
        var doc = model.SelectedDocument!;
        var tools = model.ToolSelection;
        tools.SelectTool("Selection");
        var select = Assert.IsType<SelectTool>(tools.ActiveTool);
        select.Start(doc.WorldEditor, new(2, 2), true, false, KeyModifiers.Control);
        select.Drag(doc.WorldEditor, new(5, 8), true, false);
        select.Finish();
        Assert.Equal(7, doc.Selection.SelectionArea.Width);
        Assert.Equal(7, doc.Selection.SelectionArea.Height);
        select.Start(doc.WorldEditor, new(4, 5), true, false, KeyModifiers.Control);
        select.Finish();
        Assert.Equal(5, doc.Selection.SelectionArea.Width);
        Assert.Equal(4, doc.Selection.SelectionArea.Height);
        select.Start(doc.WorldEditor, new(10, 10), true, false, KeyModifiers.Shift);
        select.Finish();
        Assert.Equal(7, doc.Selection.SelectionArea.Width);
        Assert.Equal(6, doc.Selection.SelectionArea.Height);
        doc.NavigateHistory(1);
        Assert.Equal(7, doc.Selection.SelectionArea.Height);
    }

    [AvaloniaFact]
    public void WireRoutingHonorsDirectionChainingCancelAndUndo()
    {
        using var model = WindowModel();
        var doc = model.SelectedDocument!;
        var tools = model.ToolSelection;
        tools.SelectTool("Pencil");
        tools.TilePicker.PaintMode = PaintMode.Wire;
        tools.TilePicker.RedWireActive = true;
        tools.SetWireMode90();
        tools.SetRouteVertical();
        var pencil = Assert.IsType<PencilTool>(tools.ActiveTool);
        void Click(int x, int y, bool cancel = false)
        {
            pencil.Start(doc.WorldEditor, new(x, y), !cancel, cancel);
            pencil.Finish();
        }
        int anchorChanges = 0;
        tools.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(tools.RouteAnchor)) anchorChanges++;
        };
        Click(2, 2);
        Assert.Equal(1, anchorChanges);
        var preview = tools.CalculateRoute(new(6, 5));
        Click(6, 5);
        Assert.All(preview, p => Assert.True(doc.World.Tiles[p.X, p.Y].WireRed));
        Assert.True(doc.World.Tiles[2, 5].WireRed);
        Assert.True(doc.World.Tiles[6, 5].WireRed);
        Assert.False(doc.World.Tiles[6, 2].WireRed);
        Click(11, 8);
        Assert.True(doc.World.Tiles[6, 8].WireRed);
        Click(10, 7, true);
        Assert.Empty(tools.CalculateRoute(new(12, 8)));
        Assert.False(tools.CancelRoute());
        Assert.Equal(3, doc.UndoManager.CurrentIndex);
        doc.NavigateHistory(2);
        Assert.True(doc.World.Tiles[6, 5].WireRed);
        Assert.False(doc.World.Tiles[6, 8].WireRed);
        Click(12, 8);
        Assert.False(doc.World.Tiles[11, 8].WireRed);
        Assert.True(tools.CancelRoute());
        tools.CycleWireMode();
        Assert.True(tools.IsWireMode45);
        tools.CycleWireMode();
        Assert.False(tools.IsRouting);
    }

    [AvaloniaFact]
    public void RoutedPlatformStairsUseTheSharedMiterFramesAndUndoTheWholePath()
    {
        using var model = WindowModel();
        var doc = model.SelectedDocument!;
        var tools = model.ToolSelection;
        tools.SelectTool("Pencil");
        tools.TilePicker.PaintMode = PaintMode.Platform;
        tools.TilePicker.PlatformStyle = 2;
        tools.SetWireMode45();
        tools.WireChainMode = false;
        var pencil = Assert.IsType<PencilTool>(tools.ActiveTool);
        pencil.Start(doc.WorldEditor, new(5, 5), true, false);
        pencil.Finish();
        var path = tools.CalculateRoute(new(12, 12));
        pencil.Start(doc.WorldEditor, new(12, 12), true, false);
        pencil.Finish();
        Assert.Null(tools.RouteAnchor);
        Assert.Contains(path, p => doc.World.Tiles[p.X, p.Y].U >= 8 * 18);
        Assert.All(path, p =>
        {
            Assert.Equal(19, doc.World.Tiles[p.X, p.Y].Type);
            Assert.Equal(36, doc.World.Tiles[p.X, p.Y].V);
        });
        doc.NavigateHistory(0);
        Assert.All(path, p => Assert.False(doc.World.Tiles[p.X, p.Y].IsActive));
    }

    [AvaloniaFact]
    public void ConstrainedStrokeAndPointToPointLinesUseTheSharedGeometry()
    {
        using var model = WindowModel();
        var doc = model.SelectedDocument!;
        var tools = model.ToolSelection;
        tools.SelectTool("Pencil");
        tools.TilePicker.TileStyleActive = false;
        tools.TilePicker.WallStyleActive = true;
        tools.TilePicker.Wall = 2;
        var pencil = Assert.IsType<PencilTool>(tools.ActiveTool);
        pencil.Start(doc.WorldEditor, new(2, 2), true, false, KeyModifiers.Control);
        pencil.Drag(doc.WorldEditor, new(6, 3), true, false);
        pencil.Drag(doc.WorldEditor, new(10, 9), true, false);
        pencil.Finish();
        Assert.Equal(2, doc.World.Tiles[10, 2].Wall);
        Assert.Equal(0, doc.World.Tiles[10, 9].Wall);
        pencil.Start(doc.WorldEditor, new(3, 6), true, false, KeyModifiers.Shift);
        pencil.Finish();
        pencil.Start(doc.WorldEditor, new(10, 6), true, false, KeyModifiers.Shift);
        pencil.Finish();
        Assert.Equal(2, doc.World.Tiles[6, 6].Wall);
    }

    [AvaloniaFact]
    public void SprayAppliesTheChosenDensityAndCanBeUndone()
    {
        using var model = WindowModel();
        var doc = model.SelectedDocument!;
        var tools = model.ToolSelection;
        tools.SelectTool("Brush");
        tools.TilePicker.TileStyleActive = false;
        tools.TilePicker.WallStyleActive = true;
        tools.TilePicker.Wall = 2;
        tools.Brush.Shape = BrushShape.Square;
        tools.Brush.Width = tools.Brush.Height = 10;
        tools.Brush.IsSpray = true;
        tools.Brush.SprayDensity = 10;
        var brush = Assert.IsType<BrushTool>(tools.ActiveTool);
        brush.Start(doc.WorldEditor, new(15, 15), true, false);
        brush.Finish();
        Assert.Equal(10, doc.World.Tiles.Cast<Tile>().Count(t => t.Wall == 2));
        doc.NavigateHistory(0);
        Assert.DoesNotContain(doc.World.Tiles.Cast<Tile>(), t => t.Wall == 2);
    }

    [AvaloniaFact]
    public void OneStrokeHasOneUndoStepAndOnlyTouchesSelectedTiles()
    {
        using var model = WindowModel();
        var doc = model.SelectedDocument!;
        var tools = model.ToolSelection;
        tools.SelectTool("Selection");
        var select = Assert.IsType<SelectTool>(tools.ActiveTool);
        select.Start(doc.WorldEditor, new(2, 2), true, false);
        select.Drag(doc.WorldEditor, new(4, 4), true, false);
        tools.SelectTool("Pencil");
        Assert.Single(doc.UndoManager.History);
        Assert.False(doc.IsModified);
        tools.TilePicker.TileStyleActive = false;
        tools.TilePicker.WallStyleActive = true;
        tools.TilePicker.Wall = 2;
        var pencil = Assert.IsType<PencilTool>(tools.ActiveTool);
        var updates = new List<(int, int)>();
        doc.TilesChanged += (x, y, _, _) => updates.Add((x, y));
        pencil.Drag(doc.WorldEditor, new(2, 3), true, false);
        Assert.Empty(updates);
        pencil.Start(doc.WorldEditor, new(0, 3), true, false);
        pencil.Drag(doc.WorldEditor, new(6, 3), true, false);
        pencil.Finish();
        pencil.Finish();
        Assert.Equal([(2, 3), (3, 3), (4, 3)], updates);
        Assert.Equal(2, doc.UndoManager.CurrentIndex);
        Assert.True(doc.IsModified);
        Assert.Equal(2, doc.World.Tiles[3, 3].Wall);
        doc.NavigateHistory(1);
        Assert.Equal(0, doc.World.Tiles[3, 3].Wall);
        Assert.False(doc.IsModified);
        doc.NavigateHistory(2);
        Assert.Equal(2, doc.World.Tiles[3, 3].Wall);
        doc.DeleteSelection(Language.menu_edit_delete);
        Assert.Equal(0, doc.World.Tiles[3, 3].Wall);
        doc.NavigateHistory(2);
        Assert.Equal(2, doc.World.Tiles[3, 3].Wall);
    }

    [AvaloniaFact]
    public void PickMaskPointAndInspectUseTheActiveWorld()
    {
        using var model = WindowModel();
        var doc = model.SelectedDocument!;
        var tools = model.ToolSelection;
        var world = doc.World;
        world.Tiles[8, 8].Wall = 3;
        tools.SelectTool("Picker");
        var picker = Assert.IsType<PickerTool>(tools.ActiveTool);
        picker.Start(doc.WorldEditor, new(8, 8), true, false);
        Assert.Equal(3, tools.TilePicker.Wall);
        picker.Start(doc.WorldEditor, new(8, 8), false, true);
        Assert.Equal(3, tools.MaskSettings.WallMaskValue);
        Assert.Equal(MaskMode.Match, tools.MaskSettings.WallMaskMode);
        tools.SelectTool("Arrow");
        world.Signs.Add(new Sign(7, 8, nameof(DocumentToolTests)));
        var arrow = Assert.IsType<ArrowTool>(tools.ActiveTool);
        arrow.Start(doc.WorldEditor, new(7, 8), false, true);
        arrow.Finish(); // lost capture
        arrow.Finish(doc.WorldEditor, new(7, 8));
        Assert.Null(doc.Inspection.SelectedObject);
        arrow.Start(doc.WorldEditor, new(7, 8), false, true);
        arrow.Finish(doc.WorldEditor, new(-1, 8));
        Assert.Null(doc.Inspection.SelectedObject);
        arrow.Start(doc.WorldEditor, new(12, 12), false, true);
        arrow.Drag(doc.WorldEditor, new(7, 8), false, true);
        Assert.Null(doc.Inspection.SelectedObject);
        arrow.Finish(doc.WorldEditor, new(7, 8));
        Assert.Same(world.Signs[0], doc.Inspection.SelectedObject);
        Assert.Equal(SidebarTab.SpecialTiles, model.Sidebar.Selected);
        Assert.False(doc.IsModified);
        tools.SelectTool("Point");
        Assert.IsType<PointTool>(tools.ActiveTool).Start(doc.WorldEditor, new(9, 10), true, false);
        Assert.Equal((9, 10), (world.SpawnX, world.SpawnY));
        Assert.True(doc.IsModified);
    }

    [AvaloniaFact]
    public void LayerChoicesSurviveSerializationAndDoNotDirtyTheWorld()
    {
        using var model = WindowModel();
        var doc = model.SelectedDocument!;
        var layers = doc.Layers;
        layers.ShowAllWires = false;
        layers.ShowRedWires = true;
        layers.ColorMode = PixelMapColorMode.Realistic;
        Assert.False(doc.IsModified);
        var copy = JsonSerializer.Deserialize<EditorPreferences>(JsonSerializer.Serialize(model.Preferences))!;
        Assert.True(copy.Layers.ShowRedWires);
        Assert.False(copy.Layers.ShowGreenWires);
        Assert.False(copy.Layers.ShowAllWires);
        Assert.Equal(PixelMapColorMode.Realistic, copy.Layers.ColorMode);
    }

    [AvaloniaFact]
    public void CompactSliderKeepsEntireThumbVisible()
    {
        var slider = new Slider { Width = 140, Height = 25 };
        var window = new Window { Content = slider, Width = 200, Height = 100 };
        try
        {
            window.Show();
            window.UpdateLayout();
            var track = slider.GetVisualDescendants().OfType<Track>().First(t => t.IsEffectivelyVisible);
            var top = track.TranslatePoint(default, slider)!.Value.Y;
            Assert.InRange(top, 0, slider.Bounds.Height - track.Bounds.Height);
        }
        finally { window.Close(); }
    }
}
