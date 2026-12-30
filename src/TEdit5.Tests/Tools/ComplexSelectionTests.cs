using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using TEdit.Editor;
using TEdit.Editor.Clipboard;
using TEdit.Editor.Undo;
using TEdit5.Controls.WorldRenderEngine;
using TEdit.Terraria;
using TEdit5.Controls;
using TEdit5.Editor;
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit5.Views;
using TEdit5.Views.Tools;
using Core = TEdit.Editor.Interaction;

namespace TEdit5.Tests.Tools;

public class ComplexSelectionTests
{
    [Test]
    public void PreviewInvalidatesOnlyChunksWhereSelectionEligibilityCanChange()
    {
        var first = new SelectionHistoryState(new(2, 2, 5, 5), true);
        var expanded = new SelectionHistoryState(new(2, 2, 6, 5), true);
        var ring = new SelectionHistoryState(first.Area, true, Ring());
        WorldPixelChunks.SelectionChangedIn(new(10, 10, 4, 4), default, first).ShouldBeTrue();
        WorldPixelChunks.SelectionChangedIn(new(10, 10, 4, 4), first, default).ShouldBeTrue();
        WorldPixelChunks.SelectionChangedIn(new(10, 10, 4, 4), first, expanded).ShouldBeFalse();
        WorldPixelChunks.SelectionChangedIn(new(3, 3, 2, 2), first, expanded).ShouldBeFalse();
        WorldPixelChunks.SelectionChangedIn(new(7, 3, 2, 2), first, expanded).ShouldBeTrue();
        WorldPixelChunks.SelectionChangedIn(new(3, 3, 2, 2), first, ring).ShouldBeTrue();
        WorldPixelChunks.SelectionChangedIn(new(3, 3, 2, 2), ring, ring).ShouldBeFalse();

        var basis = SelectionRegion.FromPredicate(new(1, 2, 391, 230), (x, y) => x != 2 || y != 2);
        var cut = basis.Combine(SelectionRegion.Rectangle(new(207, 117, 1, 1)), SelectionCombine.Subtract);
        var original = new SelectionHistoryState(basis.Bounds, true, basis);
        var edited = new SelectionHistoryState(cut.Bounds, true, cut);
        WorldPixelChunks.SelectionChangedIn(new(0, 0, 128, 128), original, edited).ShouldBeFalse();
        WorldPixelChunks.SelectionChangedIn(new(128, 0, 128, 128), original, edited).ShouldBeTrue();
        WorldPixelChunks.SelectionChangedIn(new(128, 128, 128, 128), original, edited).ShouldBeFalse();
    }

    [Test]
    public void SelectionOutlineIncludesHolesAndNeverOutlinesTheViewport()
    {
        var ring = Ring();
        var edges = SelectionOutline.Edges(ring, ring.Bounds).ToArray();
        edges.Sum(e => e.Right - e.X + e.Bottom - e.Y).ShouldBe(32);
        edges.ShouldContain((3, 3, 6, 3));
        edges.ShouldContain((3, 6, 6, 6));
        SelectionOutline.Edges(SelectionRegion.Rectangle(ring.Bounds), new(3, 3, 2, 2)).ShouldBeEmpty();
        var clipped = SelectionOutline.Edges(ring, new(4, 2, 2, 5)).ToArray();
        clipped.Length.ShouldBe(4);
        clipped.All(e => e.X == 4 && e.Right == 6 && e.Y == e.Bottom).ShouldBeTrue();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void SelectionOutlinePausesWhenAllEdgesAreOffScreen()
    {
        var selection = new Selection();
        selection.SetRectangle(new(0, 0), new(100, 100));
        var outline = new SelectionOutline();
        try
        {
            outline.Update(selection, default, 16, new(100, 100));
            outline.IsAnimating.ShouldBeTrue();
            outline.Update(selection, new(.5, .5), 16, new(100, 100));
            outline.IsAnimating.ShouldBeFalse();
            selection.SetRegion(SelectionRegion.FromPredicate(new(0, 0, 400, 400), (x, y) => (x + y) % 2 == 0));
            outline.Update(selection, default, .5, new(200, 200));
            outline.IsAnimating.ShouldBeFalse();
            outline.Update(selection, default, 1, new(400, 400));
            outline.IsAnimating.ShouldBeFalse();
            outline.Update(selection, default, 16, new(100, 100));
            outline.IsAnimating.ShouldBeTrue();
        }
        finally { outline.Clear(); }
    }

    private static MainWindowViewModel Open()
    {
        var tools = new ToolSelectionViewModel([new ArrowTool(), new SelectTool(), new PencilTool(), new BrushTool(), new FillTool()]);
        var world = new World(32, 32, nameof(ComplexSelectionTests), 42)
        {
            Version = WorldConfiguration.CompatibleVersion, Tiles = new Tile[32, 32]
        };
        var model = new MainWindowViewModel(new DocumentService(), tools);
        model.ReplaceDocument(new DocumentViewModel(world, tools, tools.TilePicker));
        tools.SelectTool("Selection");
        return model;
    }

    private static void Drag(DocumentViewModel doc, Point a, Point b)
    {
        var tool = doc.ToolSelection.ActiveTool.ShouldBeOfType<SelectTool>();
        tool.Start(doc.WorldEditor, a, true, false);
        tool.Drag(doc.WorldEditor, b, true, false);
        tool.Finish();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void TemporaryModesUseTheFirstPressAndKeepTheToolbarDefault()
    {
        using var model = Open();
        var doc = model.SelectedDocument!;
        var options = doc.Session.Tools.Selection;
        var select = doc.ToolSelection.ActiveTool.ShouldBeOfType<SelectTool>();
        foreach (var (modifiers, expected) in new[]
        {
            (KeyModifiers.None, 4),
            (KeyModifiers.Shift, 14),
            (KeyModifiers.Alt, 5),
            (KeyModifiers.Shift | KeyModifiers.Alt, 4),
            (KeyModifiers.Control | KeyModifiers.Alt, 10),
            (KeyModifiers.Control | KeyModifiers.Shift, 9),
        })
        {
            options.Combine = SelectionCombine.Intersect;
            doc.Selection.SetRectangle(new(2, 2), new(4, 4));
            select.Start(doc.WorldEditor, new(3, 3), true, false, modifiers);
            select.Drag(doc.WorldEditor, new(5, 5), true, false, KeyModifiers.None);
            select.Finish();
            doc.Selection.Count.ShouldBe(expected, modifiers.ToString());
            options.Combine.ShouldBe(SelectionCombine.Intersect);
        }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void PolygonUsesFirstVertexModeUntilClosedOrCancelled()
    {
        using var model = Open();
        var doc = model.SelectedDocument!;
        var options = doc.Session.Tools.Selection;
        options.Shape = Core.SelectionShape.Polygon;
        var select = doc.ToolSelection.ActiveTool.ShouldBeOfType<SelectTool>();
        doc.Selection.SetRectangle(new(15, 15), new(16, 16));
        select.Start(doc.WorldEditor, new(2, 2), true, false, KeyModifiers.Shift);
        select.Finish();
        options.Combine = SelectionCombine.Subtract;
        Drag(doc, new(10, 2), new(10, 2));
        Drag(doc, new(2, 10), new(2, 10));
        select.Start(doc.WorldEditor, new(5, 5), false, true, KeyModifiers.Alt);
        select.Finish();
        doc.UndoManager.History.Last().Label.ShouldContain(EditorText.Get("SelectionCombine_Add"));
        doc.UndoManager.History.Last().Label.ShouldContain(EditorText.Get("SelectionShape_Polygon"));
        doc.Selection.IsValid(15, 15).ShouldBeTrue();
        doc.Selection.IsValid(4, 4).ShouldBeTrue();

        select.Start(doc.WorldEditor, new(2, 2), true, false, KeyModifiers.Shift);
        select.Finish();
        options.CancelPolygon();
        foreach (var p in new Point[] { new(2, 2), new(10, 2), new(2, 10), new(2, 2) }) Drag(doc, p, p);
        doc.Selection.IsValid(4, 4).ShouldBeFalse();
    }

    private static SelectionRegion Ring() => SelectionRegion.FromPredicate(new(2, 2, 5, 5),
        (x, y) => x == 2 || x == 6 || y == 2 || y == 6);

    [Test, MatrixDataSource, TestExecutor<HeadlessExecutor>]
    public void BrushAndFillClipEditsToSelectionsAndWallMasks(
        [Matrix("Brush", "Fill")] string name, [Matrix("none", "rectangle", "ring")] string shape)
    {
        using var model = Open();
        var doc = model.SelectedDocument!;
        var tools = model.ToolSelection;
        if (shape != "none") Drag(doc, new(10, 10), new(14, 14));
        if (shape == "ring")
        {
            tools.Settings.Selection.Combine = SelectionCombine.Subtract;
            Drag(doc, new(11, 11), new(13, 13));
        }

        tools.SelectTool(name);
        tools.Brush.Shape = BrushShape.Square;
        tools.Brush.Width = tools.Brush.Height = 20;
        tools.TilePicker.TileStyleActive = true;
        tools.TilePicker.WallStyleActive = false;
        tools.TilePicker.Tile = 6;
        tools.TilePicker.IsEraser = false;
        var tool = tools.ActiveTool.ShouldBeAssignableTo<DocumentTool>()!;
        void Click()
        {
            tool.Start(doc.WorldEditor, new(10, 10), true, false);
            tool.Finish();
        }
        int before = doc.UndoManager.CurrentIndex;
        Click();
        int count = 0;
        for (int x = 0; x < 32; x++)
        for (int y = 0; y < 32; y++)
        {
            if (!doc.World.Tiles[x, y].IsActive) continue;
            doc.Selection.IsValid(x, y).ShouldBeTrue();
            doc.World.Tiles[x, y].Type.ShouldBe((ushort)6);
            count++;
        }
        count.ShouldBe(shape switch { "ring" => 16, "rectangle" => 25, _ => name == "Brush" ? 400 : 1024 });
        doc.NavigateHistory(before);
        doc.World.Tiles[10, 10].IsActive.ShouldBeFalse();
        doc.NavigateHistory(before + 1);
        doc.World.Tiles[10, 10].IsActive.ShouldBeTrue();
        tools.MaskSettings.WallMaskMode = MaskMode.Match;
        tools.MaskSettings.WallMaskValue = 1;
        tools.TilePicker.IsEraser = true;
        Click();
        doc.World.Tiles[10, 10].IsActive.ShouldBeTrue();
        doc.World.Tiles[10, 10].Wall = 1;
        Click();
        doc.World.Tiles[10, 10].IsActive.ShouldBeFalse();
        doc.World.Tiles[11, 10].IsActive.ShouldBeTrue();
        tools.ClearMasks();
        tools.TilePicker.IsEraser = false;
        Click();
        doc.World.Tiles[10, 10].IsActive.ShouldBeTrue();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void SelectionGesturesRemainDistinctInHistoryWithIdenticalBounds()
    {
        using var model = Open();
        var doc = model.SelectedDocument!;
        var options = doc.Session.Tools.Selection;
        Drag(doc, new(2, 2), new(6, 6));
        options.Combine = SelectionCombine.Subtract;
        Drag(doc, new(3, 3), new(5, 5));
        doc.Selection.Count.ShouldBe(16);
        doc.Selection.IsValid(4, 4).ShouldBeFalse();
        doc.IsModified.ShouldBeFalse();
        doc.UndoManager.History.Last().Label.ShouldContain(EditorText.Get("SelectionCombine_Subtract"));
        options.Shape = Core.SelectionShape.Move;
        Drag(doc, new(2, 2), new(9, 9));
        doc.Selection.IsValid(9, 9).ShouldBeTrue();
        doc.Selection.IsValid(11, 11).ShouldBeFalse();
        doc.NavigateHistory(1);
        doc.Selection.Count.ShouldBe(25);
        doc.NavigateHistory(2);
        doc.Selection.Count.ShouldBe(16);
        doc.Selection.IsValid(4, 4).ShouldBeFalse();
        MainWindow.AdjustSelection(doc, 1, 0, false);
        doc.Selection.IsValid(5, 4).ShouldBeFalse();
        doc.Selection.IsValid(7, 4).ShouldBeTrue();
        doc.UndoManager.RedoCount.ShouldBe(0);
        doc.IsModified.ShouldBeFalse();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void WandSelectionStaysFixedAndRespectsTheSampledLayer()
    {
        using var model = Open();
        var doc = model.SelectedDocument!;
        var options = doc.Session.Tools.Selection;
        options.Shape = Core.SelectionShape.Wand;
        options.Match = Core.WandMatch.Wall;
        doc.World.Tiles[1, 2].Wall = doc.World.Tiles[2, 2].Wall = doc.World.Tiles[3, 3].Wall = 2;
        Drag(doc, new(1, 2), new(3, 3));
        doc.Selection.Count.ShouldBe(2);
        options.Contiguous = false;
        Drag(doc, new(1, 2), new(1, 2));
        doc.Selection.Count.ShouldBe(3);
        doc.World.Tiles[3, 3].Wall = 0;
        doc.Selection.IsValid(3, 3).ShouldBeTrue();
        doc.Selection.IsValid(2, 3).ShouldBeFalse();
        options.Apply(doc.Session, Core.SelectionAction.Invert);
        doc.Selection.Count.ShouldBe(1021);
        doc.NavigateHistory(2);
        doc.Selection.Count.ShouldBe(3);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void PolygonVerticesDoNotCommitUntilClosedAndBrushCanCutAHole()
    {
        using var model = Open();
        var doc = model.SelectedDocument!;
        var options = doc.Session.Tools.Selection;
        options.Shape = Core.SelectionShape.Polygon;
        foreach (var p in new Point[] { new(2, 2), new(10, 2), new(2, 10) }) Drag(doc, p, p);
        doc.UndoManager.History.ShouldBeEmpty();
        Drag(doc, new(2, 2), new(2, 2));
        doc.Selection.IsValid(9, 9).ShouldBeFalse();
        doc.Selection.IsValid(4, 4).ShouldBeTrue();
        options.Shape = Core.SelectionShape.Brush;
        options.Combine = SelectionCombine.Subtract;
        options.Radius = 0;
        Drag(doc, new(4, 4), new(6, 4));
        doc.Selection.IsValid(5, 4).ShouldBeFalse();
        doc.UndoManager.History.Count.ShouldBe(2);
        doc.NavigateHistory(1);
        doc.Selection.IsValid(5, 4).ShouldBeTrue();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void CopyCutAndPasteDistinguishAirFromHolesAcrossFilesAndTransforms()
    {
        using var model = Open();
        var doc = model.SelectedDocument!;
        doc.Selection.SetRegion(Ring());
        doc.World.Tiles[2, 2].Wall = 2;
        doc.World.Tiles[3, 3].Wall = 9;
        var buffer = ClipboardPanel.CopySelection(doc);
        buffer.Tiles[1, 1].Wall.ShouldBe((ushort)0);
        doc.DeleteSelection("Cut");
        doc.World.Tiles[2, 2].Wall.ShouldBe((ushort)0);
        doc.World.Tiles[3, 3].Wall.ShouldBe((ushort)9);
        doc.NavigateHistory(0);
        doc.World.Tiles[2, 2].Wall.ShouldBe((ushort)2);
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".TEditSch");
        try
        {
            buffer.Save(path, doc.World.Version);
            var loaded = ClipboardBuffer.Load(path);
            using (var stream = File.OpenWrite(path)) stream.SetLength(stream.Length - 6);
            Should.Throw<InvalidDataException>(() => ClipboardBuffer.Load(path));
            loaded.Coverage!.Count.ShouldBe(16);
            var rotated = loaded.Clone().FlipX().Rotate().Resize(10, 10);
            rotated.Coverage!.Contains(4, 4).ShouldBeFalse();
            rotated.Coverage.Contains(8, 8).ShouldBeTrue();
            doc.World.Tiles[7, 7].Wall = doc.World.Tiles[11, 11].Wall = 8;
            doc.PasteOptions.PasteEmpty = true;
            rotated.Paste(doc.World, new(7, 7), doc.UndoManager, doc.PasteOptions);
            doc.World.Tiles[7, 7].Wall.ShouldBe((ushort)0);
            doc.World.Tiles[11, 11].Wall.ShouldBe((ushort)8);
            doc.World.Tiles[15, 15].Wall.ShouldBe((ushort)2);
            doc.NavigateHistory(0);
            doc.World.Tiles[15, 15].Wall.ShouldBe((ushort)0);
        }
        finally { File.Delete(path); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void PaintingOneChestCornerPreservesContentsOnReplay()
    {
        using var model = Open();
        var doc = model.SelectedDocument!;
        for (int x = 2; x <= 3; x++)
        for (int y = 2; y <= 3; y++)
            doc.World.Tiles[x, y] = new Tile { IsActive = true, Type = 21, U = (short)(18 * (x - 2)), V = (short)(18 * (y - 2)) };
        doc.World.Chests.Add(new Chest(2, 2) { Name = "Keep" });
        doc.Selection.SetRectangle(new(2, 2), new(3, 3));
        doc.Session.CopySelection(doc.Selection.SelectionArea).Coverage.ShouldBeNull();
        doc.Selection.SetRectangle(new(2, 2), new(2, 2));
        foreach (var copy in new[] { ClipboardPanel.CopySelection(doc), doc.Session.CopySelection(doc.Selection.SelectionArea) })
        {
            copy.Tiles[0, 0].IsActive.ShouldBeTrue();
            copy.Coverage.ShouldBeNull();
        }
        var cut = ClipboardPanel.CopySelection(doc, cut: true);
        cut.Chests.ShouldBeEmpty();
        cut.Coverage!.Count.ShouldBe(0);
        doc.DeleteSelection("Delete");
        doc.World.Chests.ShouldHaveSingleItem().Name.ShouldBe("Keep");
        doc.Selection.SetRegion(Ring());
        ClipboardPanel.CopySelection(doc).Chests.ShouldBeEmpty();
        doc.DeleteSelection("Delete");
        doc.World.Chests.ShouldHaveSingleItem().Name.ShouldBe("Keep");
        doc.NavigateHistory(0);
        doc.UndoManager.SaveTile(3, 3);
        doc.World.Tiles[3, 3].Wall = 1;
        doc.UndoManager.SaveUndo("Wall");
        for (int i = 0; i < 2; i++)
        {
            doc.NavigateHistory(0);
            doc.World.Chests.ShouldHaveSingleItem().Name.ShouldBe("Keep");
            doc.NavigateHistory(1);
            doc.World.Chests.ShouldHaveSingleItem().Name.ShouldBe("Keep");
        }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task PasteCanClipToDestinationOrClearAndRestoreSelectionInOneEdit()
    {
        using var model = Open();
        var doc = model.SelectedDocument!;
        var source = new ClipboardBuffer(new(5, 5));
        for (int i = 0; i < 5; i++)
        for (int j = 0; j < 5; j++) source.Tiles[i, j].Wall = 3;
        doc.Selection.SetRegion(Ring());
        doc.SelectedSchematic = source;
        doc.CursorTileCoordinate = new(2, 2);
        doc.StartPaste();
        doc.Paste!.LimitToSelection = true;
        doc.Paste.PreviewRegion()!.Count.ShouldBe(16);
        await doc.Paste.AcceptAsync();
        doc.Selection.Count.ShouldBe(16);
        doc.World.Tiles[2, 2].Wall.ShouldBe((ushort)3);
        doc.World.Tiles[4, 4].Wall.ShouldBe((ushort)0);
        doc.NavigateHistory(0);
        doc.StartPaste();
        await doc.Paste!.AcceptAsync();
        doc.UndoManager.History.ShouldHaveSingleItem();
        doc.World.Tiles[4, 4].Wall.ShouldBe((ushort)3);
        doc.Selection.IsActive.ShouldBeFalse();
        doc.NavigateHistory(0);
        doc.Selection.Count.ShouldBe(16);
        doc.NavigateHistory(1);
        doc.Selection.IsActive.ShouldBeFalse();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void ClippingOneSpriteCellLeavesWholeSpriteOut()
    {
        using var model = Open();
        var doc = model.SelectedDocument!;
        var buffer = new ClipboardBuffer(new(2, 2));
        for (int x = 0; x < 2; x++)
        for (int y = 0; y < 2; y++)
            buffer.Tiles[x, y] = new Tile { IsActive = true, Type = 21, U = (short)(18 * x), V = (short)(18 * y) };
        buffer.Chests.Add(new Chest(0, 0) { Name = "Treasure" });
        buffer.Paste(doc.World, new(2, 2), doc.UndoManager, doc.PasteOptions, destination: Ring());
        doc.World.Tiles[2, 2].IsActive.ShouldBeFalse();
        doc.World.Tiles[3, 2].IsActive.ShouldBeFalse();
        doc.World.Chests.ShouldBeEmpty();
        doc.UndoManager.History.ShouldBeEmpty();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void PencilCrossesAHoleAndStillHonorsIndependentPaintMasks()
    {
        using var model = Open();
        var doc = model.SelectedDocument!;
        var tools = model.ToolSelection;
        doc.Selection.SetRegion(Ring());
        tools.SelectTool("Pencil");
        tools.TilePicker.TileStyleActive = false;
        tools.TilePicker.WallStyleActive = true;
        tools.TilePicker.Wall = 2;
        var pencil = tools.ActiveTool.ShouldBeOfType<PencilTool>();
        void Paint()
        {
            pencil.Start(doc.WorldEditor, new(0, 4), true, false);
            pencil.Drag(doc.WorldEditor, new(9, 4), true, false);
            pencil.Finish();
        }
        Paint();
        doc.World.Tiles[2, 4].Wall.ShouldBe((ushort)2);
        doc.World.Tiles[4, 4].Wall.ShouldBe((ushort)0);
        doc.World.Tiles[6, 4].Wall.ShouldBe((ushort)2);
        doc.NavigateHistory(0);
        doc.World.Tiles[2, 4].Wall.ShouldBe((ushort)0);
        tools.MaskSettings.TileMaskValue = 1;
        tools.MaskSettings.TileMaskMode = MaskMode.Match;
        doc.World.Tiles[6, 4] = new Tile { IsActive = true, Type = 1 };
        Paint();
        doc.World.Tiles[2, 4].Wall.ShouldBe((ushort)0);
        doc.World.Tiles[6, 4].Wall.ShouldBe((ushort)2);
        doc.Selection.Count.ShouldBe(16);
        tools.Settings.Selection.Apply(doc.Session, Core.SelectionAction.FromMask);
        doc.Selection.Count.ShouldBe(1);
        doc.Selection.IsValid(6, 4).ShouldBeTrue();
        doc.NavigateHistory(1);
        doc.Selection.Count.ShouldBe(16);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void LassoCombinesWithEllipseAndNoOpDoesNotEraseRedo()
    {
        using var model = Open();
        var doc = model.SelectedDocument!;
        var tools = model.ToolSelection;
        var options = tools.Settings.Selection;
        options.Shape = Core.SelectionShape.Lasso;
        var select = tools.ActiveTool.ShouldBeOfType<SelectTool>();
        select.Start(doc.WorldEditor, new(2, 2), true, false);
        select.Drag(doc.WorldEditor, new(8, 2), true, false);
        select.Drag(doc.WorldEditor, new(2, 8), true, false);
        select.Finish();
        doc.Selection.IsValid(7, 7).ShouldBeFalse();
        doc.Selection.IsValid(3, 3).ShouldBeTrue();
        options.Shape = Core.SelectionShape.Ellipse;
        options.Combine = SelectionCombine.Add;
        Drag(doc, new(4, 4), new(9, 9));
        doc.Selection.IsValid(7, 7).ShouldBeTrue();
        doc.NavigateHistory(1);
        Drag(doc, new(3, 3), new(3, 3));
        doc.UndoManager.RedoCount.ShouldBe(1);
        doc.NavigateHistory(2);
        doc.Selection.IsValid(7, 7).ShouldBeTrue();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void ContextStripSelectsWandAndCombineMode()
    {
        using var model = Open();
        var tools = model.ToolSelection;
        var strip = new ContextStripView { DataContext = tools };
        var owner = new Window { Content = strip, Width = 875, Height = 112 };
        try
        {
            owner.Show();
            strip.FindControl<ToolOptions>("SelectionShapePicker")!.SelectedItem = Core.SelectionShape.Wand;
            strip.FindControl<SelectionModeStrip>("SelectionModePicker")!.SelectedItem = SelectionCombine.Add;
            strip.FindControl<ToolOptions>("WandPicker")!.SelectedItem = Core.WandMatch.Wall;
            model.SelectedDocument!.Selection.SetRegion(Ring());
            owner.UpdateLayout();
            tools.Settings.Selection.IsWand.ShouldBeTrue();
            tools.Settings.Selection.Combine.ShouldBe(SelectionCombine.Add);
            tools.Settings.Selection.Match.ShouldBe(Core.WandMatch.Wall);
        }
        finally { owner.Close(); }
    }
}
