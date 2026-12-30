using TUnit.Assertions.Enums;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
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

    [Test, TestExecutor<HeadlessExecutor>]
    public void SelectionHandleReleaseDuringAutosaveDoesNotCommitTwice()
    {
        using var model = WindowModel();
        var doc = model.SelectedDocument!;
        var tools = model.ToolSelection;
        tools.SelectTool("Selection");
        doc.Selection.SetRectangle(new(2, 3), new(5, 6));
        var original = doc.Selection.SelectionArea;
        tools.BeginSelectionResize(1, 1);
        tools.ResizeSelection(9, 10);
        doc.Selection.SelectionArea.ShouldNotBe(original);
        tools.FinishGesture();
        // Pointer release runs outside the autosave's ownership scope.
        doc.Session.Operations.TryAcquire(true, null, out var save, "autosave");
        save.ShouldNotBeNull();
        using (save)
        {
            tools.FinishSelectionResize();
            tools.BeginSelectionResize(1, 1);
            tools.IsResizingSelection.ShouldBeFalse();
        }
        doc.UndoManager.History.ShouldHaveSingleItem();
        doc.UndoManager.Undo();
        doc.Selection.SelectionArea.ShouldBe(original);
    }

    [Test, TestExecutor<HeadlessExecutor>, MatrixDataSource]
    public async Task StrokeCommitsExactlyTheReportedTiles(
        [Matrix("Pencil", "Brush", "Morph", "Hammer", "Sprite2")] string name,
        [Matrix("click", "drag", "line", "constrained", "switch", "capture", "detach")] string gesture)
    {
        using var model = WindowModel();
        var doc = model.SelectedDocument!;
        var tools = model.ToolSelection;
        var tiles = doc.World.Tiles;
        tools.Brush.Shape = BrushShape.Square;
        tools.Brush.Width = tools.Brush.Height = 1;
        tools.TilePicker.TileStyleActive = false;
        tools.TilePicker.WallStyleActive = true;
        tools.TilePicker.Wall = 2;
        tools.Morph.EnableMoss = false;
        if (name == "Sprite2")
            doc.Inspection.GetSprites(doc).SelectedStyle = new()
                { Tile = 4, SizeTiles = new(1, 1), SizePixelsInterval = new(18, 18) };
        else tools.SelectTool(name);

        if (name == "Morph")
            for (int x = 7; x <= 11; x++)
                tiles[x, 7] = new Tile { Type = 203, IsActive = true };
        if (name == "Hammer")
            foreach (int x in new[] { 7, 11 })
                tiles[x, 7] = tiles[x - 1, 7] = tiles[x, 8] = new Tile { Type = 1, IsActive = true };

        var before = (Tile[,])tiles.Clone();
        var dirty = new List<(int X, int Y, int Height, int Width)>();
        doc.TilesChanged += (x, y, h, w) => dirty.Add((x, y, h, w));
        var tool = tools.ActiveTool.ShouldBeAssignableTo<StrokeTool>()!;
        var modifiers = gesture switch
        {
            "click" or "drag" => KeyModifiers.None,
            "constrained" => KeyModifiers.Control,
            _ => KeyModifiers.Shift
        };
        var changed = from x in Enumerable.Range(0, doc.World.TilesWide)
                      from y in Enumerable.Range(0, doc.World.TilesHigh)
                      where tiles[x, y] != before[x, y]
                      select (x, y);
        tool.Name.ShouldBe(name);
        tool.Start(doc.WorldEditor, new(7, 7), true, false, modifiers);
        if (gesture != "click")
            tool.Drag(doc.WorldEditor, new(11, gesture == "constrained" ? 8 : 7), true, false);
        if (modifiers == KeyModifiers.Shift)
        {
            changed.ShouldBeEmpty();
            dirty.ShouldBeEmpty();
            doc.UndoManager.History.ShouldBeEmpty();
        }
        EndGesture(doc, tool, gesture);
        doc.UndoManager.History.ShouldHaveSingleItem();
        // A late release after interruption must not finish the stroke twice.
        tool.Finish(doc.WorldEditor, new(11, 7));

        int[] xs = gesture == "click" ? [7] : name == "Hammer" ? [7, 11] : [7, 8, 9, 10, 11];
        // A deferred square stamp advances from the anchor without stamping it.
        if (modifiers == KeyModifiers.Shift && tool is AreaTool) xs = xs[1..];
        dirty.OrderBy(p => p.X).ShouldBe(xs.Select(x => (x, 7, 1, 1)));
        changed.ShouldBe(xs.Select(x => (x, 7)));
        foreach (int x in xs)
        {
            var tile = tiles[x, 7];
            switch (name)
            {
                case "Hammer": tile.BrickStyle.ShouldBe(BrickStyle.SlopeTopRight); break;
                case "Morph": tile.Type.ShouldBe((ushort)1); break;
                case "Sprite2":
                    tile.IsActive.ShouldBeTrue();
                    (tile.Type, tile.U, tile.V).ShouldBe(((ushort)4, (short)0, (short)0));
                    break;
                default: tile.Wall.ShouldBe((ushort)2); break;
            }
        }
        await Assert.That(doc.UndoManager.History).HasSingleItem();
        doc.NavigateHistory(0);
        changed.ShouldBeEmpty();
    }

    private static void EndGesture(DocumentViewModel doc, DocumentTool tool, string gesture)
    {
        switch (gesture)
        {
            case "switch": doc.ToolSelection.SelectTool(tool is PencilTool ? "Arrow" : "Pencil"); break;
            case "capture": tool.LeaveWindow(doc.WorldEditor, default, default); break;
            case "detach": doc.ToolSelection.Document = null; break;
            default: tool.Finish(doc.WorldEditor, new(11, 7)); break;
        }
    }

    [Test, TestExecutor<HeadlessExecutor>, MatrixDataSource]
    public async Task InterruptedGesturesWithoutTileEditsDoNotInvalidateTiles(
        [Matrix("Arrow", "Picker", "Point", "Selection")] string name,
        [Matrix("switch", "capture", "detach")] string gesture)
    {
        using var model = WindowModel();
        var doc = model.SelectedDocument!;
        var tools = model.ToolSelection;
        tools.SelectTool(name);
        var tool = tools.ActiveTool.ShouldBeAssignableTo<DocumentTool>()!;
        doc.World.Signs.Add(new Sign(7, 7, nameof(DocumentToolTests)));
        doc.World.Tiles[7, 7].Wall = 3;
        int notifications = 0;
        doc.TilesChanged += (_, _, _, _) => notifications++;
        tool.Start(doc.WorldEditor, new(7, 7), name != "Arrow", name == "Arrow");
        EndGesture(doc, tool, gesture);
        tool.Finish(doc.WorldEditor, new(7, 7));

        await Assert.That(notifications).IsEqualTo(0);
        doc.UndoManager.History.Count.ShouldBe(name == "Selection" ? 1 : 0);
        switch (name)
        {
            case "Arrow": doc.Inspection.SelectedObject.ShouldBeNull(); break;
            case "Picker": tools.TilePicker.Wall.ShouldBe(3); break;
            case "Point": (doc.World.SpawnX, doc.World.SpawnY).ShouldBe((7, 7)); break;
            case "Selection":
                doc.Selection.IsActive.ShouldBeTrue();
                doc.NavigateHistory(0);
                doc.Selection.IsActive.ShouldBeFalse();
                break;
        }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task FloodStopsAtDisconnectedWallsAndSelectionEdgesAndUndoesAsOneEdit()
    {
        using var model = WindowModel();
        var doc = model.SelectedDocument!;
        var tools = model.ToolSelection;
        tools.TilePicker.TileStyleActive = false;
        tools.TilePicker.WallStyleActive = true;
        tools.TilePicker.Wall = 2;
        tools.SelectTool("Fill");
        var fill = tools.ActiveTool.ShouldBeOfType<FillTool>();
        doc.Selection.SetRectangle(new(0, 0), new(6, 3));
        for (int y = 0; y <= 3; y++) doc.World.Tiles[4, y].Wall = 1;
        var spans = new List<(int X, int Y, int Height, int Width)>();
        doc.TilesChanged += (x, y, h, w) => spans.Add((x, y, h, w));
        fill.Start(doc.WorldEditor, new(8, 0), true, false);
        fill.Finish();
        await Assert.That(doc.UndoManager.History).IsEmpty();
        fill.Start(doc.WorldEditor, new(0, 0), true, false);
        fill.Finish();
        spans.OrderBy(p => p.Y).ShouldBe(Enumerable.Range(0, 4).Select(y => (0, y, 1, 4)));
        await Assert.That(doc.World.Tiles[3, 3].Wall).IsEqualTo(2);
        await Assert.That(doc.World.Tiles[4, 2].Wall).IsEqualTo(1);
        await Assert.That(doc.World.Tiles[5, 3].Wall).IsEqualTo(0);
        await Assert.That(doc.World.Tiles[2, 4].Wall).IsEqualTo(0);
        await Assert.That(doc.UndoManager.History.ShouldHaveSingleItem().Label).IsEqualTo(Language.tool_fill_title);
        doc.NavigateHistory(0);
        await Assert.That(doc.World.Tiles[0, 0].Wall).IsEqualTo(0);
        await Assert.That(doc.World.Tiles[3, 3].Wall).IsEqualTo(0);
        doc.WorldEditor.SetPixel(3, 3);
        await Assert.That(doc.World.Tiles[3, 3].Wall).IsEqualTo(2);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task LiquidFloodRespectsSolidTilesAndLiquidBoundaries()
    {
        using var model = WindowModel();
        var doc = model.SelectedDocument!;
        var tools = model.ToolSelection;
        tools.TilePicker.PaintMode = PaintMode.Liquid;
        tools.TilePicker.LiquidType = LiquidType.Water;
        tools.SelectTool("Fill");
        var fill = tools.ActiveTool.ShouldBeOfType<FillTool>();
        doc.Selection.SetRectangle(new(1, 3), new(5, 3));
        doc.World.Tiles[2, 3] = new Tile { Type = 1, IsActive = true };
        doc.World.Tiles[4, 3] = new Tile { LiquidType = LiquidType.Honey, LiquidAmount = 100 };
        fill.Start(doc.WorldEditor, new(3, 3), true, false);
        fill.Finish();
        await Assert.That(doc.World.Tiles[3, 3].LiquidAmount).IsEqualTo(255);
        await Assert.That(doc.World.Tiles[1, 3].LiquidAmount).IsEqualTo(0);
        await Assert.That(doc.World.Tiles[4, 3].LiquidAmount).IsEqualTo(100);
        await Assert.That(doc.World.Tiles[5, 3].LiquidAmount).IsEqualTo(0);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task HammerAppliesTheSharedSlopeRulesOnlyToTheSelectedTile()
    {
        using var model = WindowModel();
        var doc = model.SelectedDocument!;
        var tools = model.ToolSelection;
        tools.SelectTool("Hammer");
        var hammer = tools.ActiveTool.ShouldBeOfType<HammerTool>();
        doc.Selection.SetRectangle(new(7, 7), new(7, 7));
        doc.World.Tiles[7, 7] = doc.World.Tiles[6, 7] = doc.World.Tiles[7, 8] =
            new Tile { Type = 1, IsActive = true };
        hammer.Start(doc.WorldEditor, new(7, 7), true, false);
        hammer.Finish();
        await Assert.That(doc.World.Tiles[7, 7].BrickStyle).IsEqualTo(BrickStyle.SlopeTopRight);
        await Assert.That(doc.World.Tiles[6, 7].BrickStyle).IsEqualTo(BrickStyle.Full);
        doc.NavigateHistory(0);
        await Assert.That(doc.World.Tiles[7, 7].BrickStyle).IsEqualTo(BrickStyle.Full);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task SpriteRequiresTheWholeFootprintAndRestoresChestAndActuatorOnRedo()
    {
        using var model = WindowModel();
        var doc = model.SelectedDocument!;
        var tools = model.ToolSelection;
        tools.TilePicker.ExtrasActive = true;
        tools.TilePicker.Actuator = true;
        var browser = doc.Inspection.GetSprites(doc);
        browser.SelectedStyle = new() { Tile = 21, SizeTiles = new(2, 2), SizePixelsInterval = new(18, 18) };
        var sprite = tools.ActiveTool.ShouldBeOfType<SpriteTool>();
        doc.Selection.SetRectangle(new(1, 1), new(8, 8));
        sprite.Start(doc.WorldEditor, new(8, 8), true, false);
        sprite.Finish();
        await Assert.That(doc.World.Chests).IsEmpty();
        await Assert.That(doc.UndoManager.History).IsEmpty();
        sprite.Start(doc.WorldEditor, new(4, 5), true, false);
        sprite.Drag(doc.WorldEditor, new(6, 6), true, false);
        sprite.Finish();
        await Assert.That(doc.World.Chests).HasSingleItem();
        await Assert.That(doc.World.Tiles[5, 6].Type).IsEqualTo(21);
        await Assert.That(doc.World.Tiles[5, 6].V).IsEqualTo(18);
        await Assert.That(doc.World.Tiles[5, 6].Actuator).IsTrue();
        doc.NavigateHistory(0);
        await Assert.That(doc.World.Chests).IsEmpty();
        await Assert.That(doc.World.Tiles[5, 6].IsActive).IsFalse();
        doc.NavigateHistory(1);
        await Assert.That(doc.World.Chests).HasSingleItem();
        await Assert.That(doc.World.Tiles[5, 6].Actuator).IsTrue();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task MorphPurifiesStoneHonorsExclusionsAndUndoes()
    {
        using var model = WindowModel();
        var doc = model.SelectedDocument!;
        var tools = model.ToolSelection;
        tools.SelectTool("Morph");
        tools.Morph.EnableMoss = false;
        tools.Morph.ExcludedTiles.Add(WorldConfiguration.GetTileProperties(25));
        var morph = tools.ActiveTool.ShouldBeOfType<MorphTool>();
        doc.World.Tiles[4, 5] = new Tile { Type = 25, IsActive = true };
        doc.World.Tiles[5, 5] = new Tile { Type = 203, IsActive = true };
        morph.Start(doc.WorldEditor, new(4, 5), true, false);
        morph.Drag(doc.WorldEditor, new(5, 5), true, false);
        morph.Finish();
        await Assert.That(doc.World.Tiles[4, 5].Type).IsEqualTo(25);
        await Assert.That(doc.World.Tiles[5, 5].Type).IsEqualTo(1);
        doc.NavigateHistory(0);
        await Assert.That(doc.World.Tiles[5, 5].Type).IsEqualTo(203);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task FramedMorphUsesDocumentSheetsEvenWhenTheSpriteBrowserIsFiltered()
    {
        using var model = WindowModel();
        var doc = model.SelectedDocument!;
        var tools = model.ToolSelection;
        var browser = doc.Inspection.GetSprites(doc);
        var altar = browser.AllSheets.Single(s => s.Tile == 26).Default;
        SpritePlacer.Place(altar, 7, 7, doc.World);
        browser.Filter = nameof(FramedMorphUsesDocumentSheetsEvenWhenTheSpriteBrowserIsFiltered);
        await Assert.That(browser.Sheets).IsEmpty();
        tools.Brush.Width = tools.Brush.Height = 1;
        tools.Morph.Mode = MorphMode.GenerateBiome;
        tools.Morph.TargetBiome = "Hallow";
        tools.SelectTool("Morph");
        var morph = tools.ActiveTool.ShouldBeOfType<MorphTool>();
        doc.Selection.SetRectangle(new(7, 7), new(7, 7));
        morph.Start(doc.WorldEditor, new(7, 7), true, false);
        morph.Finish();
        await Assert.That(doc.World.Tiles[7, 7].Type).IsEqualTo(26);
        doc.Selection.IsActive = false;
        morph.Start(doc.WorldEditor, new(7, 7), true, false);
        morph.Finish();
        await Assert.That(doc.World.Tiles[7, 7].Type).IsEqualTo(133);
        await Assert.That(doc.World.Tiles[9, 8].Type).IsEqualTo(133);
        doc.NavigateHistory(0);
        await Assert.That(doc.World.Tiles[7, 7].Type).IsEqualTo(26);
        await Assert.That(doc.World.Tiles[9, 8].Type).IsEqualTo(26);
        await Assert.That(doc.World.Tiles[9, 8].U).IsEqualTo(36);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task AltTraceFollowsOnlyTheChosenNetworkAndNeverPaints()
    {
        using var model = WindowModel();
        var doc = model.SelectedDocument!;
        var tools = model.ToolSelection;
        tools.SelectTool("Brush");
        tools.TilePicker.RedWireActive = false;
        tools.TilePicker.BlueWireActive = true;
        doc.World.Tiles[4, 4].WireRed = doc.World.Tiles[4, 5].WireRed = true;
        doc.World.Tiles[4, 4].WireBlue = doc.World.Tiles[5, 4].WireBlue = true;
        var brush = tools.ActiveTool.ShouldBeOfType<BrushTool>();
        brush.Start(doc.WorldEditor, new(4, 4), true, false, KeyModifiers.Alt);
        brush.Drag(doc.WorldEditor, new(7, 7), true, false);
        brush.Finish();
        await Assert.That(tools.WireTraceHighlight!.SetEquals([new(4, 4), new(5, 4)])).IsTrue();
        await Assert.That(tools.WireTraceColor).IsEqualTo(2);
        await Assert.That(doc.UndoManager.History).IsEmpty();
        tools.SelectTool("Arrow");
        await Assert.That(tools.WireTraceHighlight).IsNull();
        var arrow = tools.ActiveTool.ShouldBeOfType<ArrowTool>();
        arrow.Start(doc.WorldEditor, new(4, 5), false, true);
        await Assert.That(tools.WireTraceHighlight).IsNull();
        arrow.Finish(doc.WorldEditor, new(4, 5));
        await Assert.That(tools.WireTraceColor).IsEqualTo(1);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task SelectionCornerShortcutsAdjustWithUndo()
    {
        using var model = WindowModel();
        var doc = model.SelectedDocument!;
        var tools = model.ToolSelection;
        tools.SelectTool("Selection");
        var select = tools.ActiveTool.ShouldBeOfType<SelectTool>();
        select.Start(doc.WorldEditor, new(2, 2), true, false, KeyModifiers.Control);
        select.Drag(doc.WorldEditor, new(5, 8), true, false);
        select.Finish();
        await Assert.That(doc.Selection.SelectionArea.Width).IsEqualTo(7);
        await Assert.That(doc.Selection.SelectionArea.Height).IsEqualTo(7);
        select.Start(doc.WorldEditor, new(4, 5), true, false, KeyModifiers.Control);
        select.Finish();
        await Assert.That(doc.Selection.SelectionArea.Width).IsEqualTo(5);
        await Assert.That(doc.Selection.SelectionArea.Height).IsEqualTo(4);
        select.Start(doc.WorldEditor, new(10, 10), true, false,
            KeyModifiers.Control | KeyModifiers.Shift | KeyModifiers.Alt);
        select.Finish();
        await Assert.That(doc.Selection.SelectionArea.Width).IsEqualTo(7);
        await Assert.That(doc.Selection.SelectionArea.Height).IsEqualTo(6);
        doc.NavigateHistory(1);
        await Assert.That(doc.Selection.SelectionArea.Height).IsEqualTo(7);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task WireRoutingHonorsDirectionChainingCancelAndUndo()
    {
        using var model = WindowModel();
        var doc = model.SelectedDocument!;
        var tools = model.ToolSelection;
        tools.SelectTool("Pencil");
        tools.TilePicker.PaintMode = PaintMode.Wire;
        tools.TilePicker.RedWireActive = true;
        tools.SetWireMode90();
        tools.SetRouteVertical();
        var pencil = tools.ActiveTool.ShouldBeOfType<PencilTool>();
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
        await Assert.That(anchorChanges).IsEqualTo(1);
        var preview = tools.CalculateRoute(new(6, 5));
        Click(6, 5);
        foreach (var p in preview) doc.World.Tiles[p.X, p.Y].WireRed.ShouldBeTrue();
        await Assert.That(doc.World.Tiles[2, 5].WireRed).IsTrue();
        await Assert.That(doc.World.Tiles[6, 5].WireRed).IsTrue();
        await Assert.That(doc.World.Tiles[6, 2].WireRed).IsFalse();
        Click(11, 8);
        await Assert.That(doc.World.Tiles[6, 8].WireRed).IsTrue();
        Click(10, 7, true);
        await Assert.That(tools.CalculateRoute(new(12, 8))).IsEmpty();
        await Assert.That(tools.CancelRoute()).IsFalse();
        await Assert.That(doc.UndoManager.CurrentIndex).IsEqualTo(3);
        doc.NavigateHistory(2);
        await Assert.That(doc.World.Tiles[6, 5].WireRed).IsTrue();
        await Assert.That(doc.World.Tiles[6, 8].WireRed).IsFalse();
        Click(12, 8);
        await Assert.That(doc.World.Tiles[11, 8].WireRed).IsFalse();
        await Assert.That(tools.CancelRoute()).IsTrue();
        tools.CycleWireMode();
        await Assert.That(tools.IsWireMode45).IsTrue();
        tools.CycleWireMode();
        await Assert.That(tools.IsRouting).IsFalse();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task RoutedPlatformStairsUseTheSharedMiterFramesAndUndoTheWholePath()
    {
        using var model = WindowModel();
        var doc = model.SelectedDocument!;
        var tools = model.ToolSelection;
        tools.SelectTool("Pencil");
        tools.TilePicker.PaintMode = PaintMode.Platform;
        tools.TilePicker.PlatformStyle = 2;
        tools.SetWireMode45();
        tools.WireChainMode = false;
        var pencil = tools.ActiveTool.ShouldBeOfType<PencilTool>();
        pencil.Start(doc.WorldEditor, new(5, 5), true, false);
        pencil.Finish();
        var path = tools.CalculateRoute(new(12, 12));
        pencil.Start(doc.WorldEditor, new(12, 12), true, false);
        pencil.Finish();
        await Assert.That(tools.RouteAnchor).IsNull();
        await Assert.That(path).Contains(p => doc.World.Tiles[p.X, p.Y].U >= 8 * 18);
        foreach (var p in path)
        {
            doc.World.Tiles[p.X, p.Y].Type.ShouldBe((ushort)19);
            doc.World.Tiles[p.X, p.Y].V.ShouldBe((short)36);
        }
        doc.NavigateHistory(0);
        foreach (var p in path) doc.World.Tiles[p.X, p.Y].IsActive.ShouldBeFalse();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task ConstrainedStrokeAndPointToPointLinesUseTheSharedGeometry()
    {
        using var model = WindowModel();
        var doc = model.SelectedDocument!;
        var tools = model.ToolSelection;
        tools.SelectTool("Pencil");
        tools.TilePicker.TileStyleActive = false;
        tools.TilePicker.WallStyleActive = true;
        tools.TilePicker.Wall = 2;
        var pencil = tools.ActiveTool.ShouldBeOfType<PencilTool>();
        pencil.Start(doc.WorldEditor, new(2, 2), true, false, KeyModifiers.Control);
        pencil.Drag(doc.WorldEditor, new(6, 3), true, false);
        pencil.Drag(doc.WorldEditor, new(10, 9), true, false);
        pencil.Finish();
        await Assert.That(doc.World.Tiles[10, 2].Wall).IsEqualTo(2);
        await Assert.That(doc.World.Tiles[10, 9].Wall).IsEqualTo(0);
        pencil.Start(doc.WorldEditor, new(3, 6), true, false, KeyModifiers.Shift);
        pencil.Finish();
        pencil.Start(doc.WorldEditor, new(10, 6), true, false, KeyModifiers.Shift);
        pencil.Finish();
        await Assert.That(doc.World.Tiles[6, 6].Wall).IsEqualTo(2);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task SprayAppliesTheChosenDensityAndCanBeUndone()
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
        var brush = tools.ActiveTool.ShouldBeOfType<BrushTool>();
        brush.Start(doc.WorldEditor, new(15, 15), true, false);
        brush.Finish();
        await Assert.That(doc.World.Tiles.Cast<Tile>().Count(t => t.Wall == 2)).IsEqualTo(10);
        doc.NavigateHistory(0);
        await Assert.That(doc.World.Tiles.Cast<Tile>()).DoesNotContain(t => t.Wall == 2);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task OneStrokeHasOneUndoStepAndOnlyTouchesSelectedTiles()
    {
        using var model = WindowModel();
        var doc = model.SelectedDocument!;
        var tools = model.ToolSelection;
        tools.SelectTool("Selection");
        var select = tools.ActiveTool.ShouldBeOfType<SelectTool>();
        select.Start(doc.WorldEditor, new(2, 2), true, false);
        select.Drag(doc.WorldEditor, new(4, 4), true, false);
        tools.SelectTool("Pencil");
        await Assert.That(doc.UndoManager.History).HasSingleItem();
        await Assert.That(doc.IsModified).IsFalse();
        tools.TilePicker.TileStyleActive = false;
        tools.TilePicker.WallStyleActive = true;
        tools.TilePicker.Wall = 2;
        var pencil = tools.ActiveTool.ShouldBeOfType<PencilTool>();
        var updates = new List<(int, int)>();
        doc.TilesChanged += (x, y, _, _) => updates.Add((x, y));
        pencil.Drag(doc.WorldEditor, new(2, 3), true, false);
        await Assert.That(updates).IsEmpty();
        pencil.Start(doc.WorldEditor, new(0, 3), true, false);
        pencil.Drag(doc.WorldEditor, new(6, 3), true, false);
        pencil.Finish();
        pencil.Finish();
        await Assert.That(updates).IsEquivalentTo([(2, 3), (3, 3), (4, 3)], CollectionOrdering.Matching);
        await Assert.That(doc.UndoManager.CurrentIndex).IsEqualTo(2);
        await Assert.That(doc.IsModified).IsTrue();
        await Assert.That(doc.World.Tiles[3, 3].Wall).IsEqualTo(2);
        doc.NavigateHistory(1);
        await Assert.That(doc.World.Tiles[3, 3].Wall).IsEqualTo(0);
        await Assert.That(doc.IsModified).IsFalse();
        doc.NavigateHistory(2);
        await Assert.That(doc.World.Tiles[3, 3].Wall).IsEqualTo(2);
        doc.DeleteSelection(Language.menu_edit_delete);
        await Assert.That(doc.World.Tiles[3, 3].Wall).IsEqualTo(0);
        doc.NavigateHistory(2);
        await Assert.That(doc.World.Tiles[3, 3].Wall).IsEqualTo(2);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task PickMaskPointAndInspectUseTheActiveWorld()
    {
        using var model = WindowModel();
        var doc = model.SelectedDocument!;
        var tools = model.ToolSelection;
        var world = doc.World;
        world.Tiles[8, 8].Wall = 3;
        tools.SelectTool("Picker");
        var picker = tools.ActiveTool.ShouldBeOfType<PickerTool>();
        picker.Start(doc.WorldEditor, new(8, 8), true, false);
        await Assert.That(tools.TilePicker.Wall).IsEqualTo(3);
        picker.Start(doc.WorldEditor, new(8, 8), false, true);
        await Assert.That(tools.MaskSettings.WallMaskValue).IsEqualTo(3);
        await Assert.That(tools.MaskSettings.WallMaskMode).IsEqualTo(MaskMode.Match);
        tools.SelectTool("Arrow");
        world.Signs.Add(new Sign(7, 8, nameof(DocumentToolTests)));
        var arrow = tools.ActiveTool.ShouldBeOfType<ArrowTool>();
        arrow.Start(doc.WorldEditor, new(7, 8), false, true);
        arrow.Finish(); // lost capture
        arrow.Finish(doc.WorldEditor, new(7, 8));
        await Assert.That(doc.Inspection.SelectedObject).IsNull();
        arrow.Start(doc.WorldEditor, new(7, 8), false, true);
        arrow.Finish(doc.WorldEditor, new(-1, 8));
        await Assert.That(doc.Inspection.SelectedObject).IsNull();
        arrow.Start(doc.WorldEditor, new(12, 12), false, true);
        arrow.Drag(doc.WorldEditor, new(7, 8), false, true);
        await Assert.That(doc.Inspection.SelectedObject).IsNull();
        arrow.Finish(doc.WorldEditor, new(7, 8));
        await Assert.That(doc.Inspection.SelectedObject).IsSameReferenceAs(world.Signs[0]);
        await Assert.That(model.Sidebar.Selected).IsEqualTo(SidebarTab.SpecialTiles);
        await Assert.That(doc.IsModified).IsFalse();
        tools.SelectTool("Point");
        tools.ActiveTool.ShouldBeOfType<PointTool>().Start(doc.WorldEditor, new(9, 10), true, false);
        await Assert.That((world.SpawnX, world.SpawnY)).IsEqualTo((9, 10));
        await Assert.That(doc.IsModified).IsTrue();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task LayerChoicesSurviveSerializationAndDoNotDirtyTheWorld()
    {
        using var model = WindowModel();
        var doc = model.SelectedDocument!;
        var layers = doc.Layers;
        layers.ShowAllWires = false;
        layers.ShowRedWires = true;
        layers.ColorMode = PixelMapColorMode.Realistic;
        await Assert.That(doc.IsModified).IsFalse();
        var copy = JsonSerializer.Deserialize<EditorPreferences>(JsonSerializer.Serialize(model.Preferences))!;
        await Assert.That(copy.Layers.ShowRedWires).IsTrue();
        await Assert.That(copy.Layers.ShowGreenWires).IsFalse();
        await Assert.That(copy.Layers.ShowAllWires).IsFalse();
        await Assert.That(copy.Layers.ColorMode).IsEqualTo(PixelMapColorMode.Realistic);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task CompactSliderKeepsEntireThumbVisible()
    {
        var slider = new Slider { Width = 140, Height = 25 };
        var window = new Window { Content = slider, Width = 200, Height = 100 };
        try
        {
            window.Show();
            window.UpdateLayout();
            var track = slider.GetVisualDescendants().OfType<Track>().First(t => t.IsEffectivelyVisible);
            var top = track.TranslatePoint(default, slider)!.Value.Y;
            await Assert.That(top).IsBetween(0, slider.Bounds.Height - track.Bounds.Height);
        }
        finally { window.Close(); }
    }
}
