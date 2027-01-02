using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using TEdit.Editor;
using TEdit.Editor.Interaction;
using TEdit.Geometry;
using TEdit.Terraria;
using TEdit5.Editor;
using TEdit5.Controls.WorldRenderEngine;
using TEdit5.ViewModels;
using TEdit5.Views.Tools;

namespace TEdit5.Tests.Tools;

public class ShapeTests
{
    [Test, TestExecutor<HeadlessExecutor>]
    public void SharedToolRegistrationEnablesEveryToolbarSlot()
    {
        var services = new ServiceCollection();
        services.AddMouseTools();
        using var provider = services.BuildServiceProvider();
        var tools = new ToolSelectionViewModel(provider.GetServices<IMouseTool>());

        tools.Slots.Where(slot => !slot.IsAvailable).Select(slot => slot.Name).ShouldBeEmpty();
        tools.SelectTool("Shape").ShouldBeTrue();
        tools.ActiveTool.ShouldBeOfType<ShapeTool>();
    }

    private static DocumentViewModel Open()
    {
        var tools = new ToolSelectionViewModel([new ArrowTool(), new Editor.SelectTool(), new ShapeTool(), new Editor.BrushTool()]);
        var world = new World(64, 64, nameof(ShapeTests), 42)
        {
            Version = WorldConfiguration.CompatibleVersion, Tiles = new Tile[64, 64]
        };
        var doc = new DocumentViewModel(world, tools, tools.TilePicker);
        tools.Document = doc;
        tools.Selection = doc.Selection;
        tools.SelectTool("Shape");
        tools.TilePicker.TileStyleActive = true;
        tools.TilePicker.WallStyleActive = false;
        tools.TilePicker.Tile = 1;
        tools.Brush.Width = tools.Brush.Height = 3;
        tools.Brush.Shape = BrushShape.Square;
        return doc;
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void ReturningToStartRestoresSingleTileAndPasteCancelsDraft()
    {
        using var doc = Open();
        var draft = doc.ToolSelection.Drawing;
        draft.Begin(new(20, 20), 8);
        draft.Drag(new(5, 9), false);
        draft.Drag(new(20, 20), false);
        draft.End();
        (draft.Width, draft.Height).ShouldBe((1, 1));
        doc.SelectedSchematic = new TEdit.Editor.Clipboard.ClipboardBuffer(new(2, 2));
        doc.StartPaste();
        draft.Active.ShouldBeFalse();
        doc.UndoManager.History.ShouldBeEmpty();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void HandlesRemainUsableBeyondTheWorldEdgeAndSkewIgnoresVerticalMotion()
    {
        using var doc = Open();
        var draft = doc.ToolSelection.Drawing;
        var tool = doc.ToolSelection.ActiveTool.ShouldBeOfType<ShapeTool>();
        tool.Zoom = 10;
        tool.Start(doc.WorldEditor, new(4, 0), true, false);
        tool.Drag(doc.WorldEditor, new(27, 12), true, false);
        tool.Finish();
        var knob = draft.Handles(10).Single(h => h.Kind == Grip.Rotate).Position;
        knob.Y.ShouldBeLessThan(0);
        tool.Start(doc.WorldEditor, knob, true, false);
        tool.Drag(doc.WorldEditor, draft.Frame.Center + new Vector(10, 0), true, false);
        tool.Finish();
        draft.Rotation.ShouldBe(90);
        draft.Rotation = 0;
        draft.Skew = 30;
        var shear = draft.Handles(10).Single(h => h.Kind == Grip.Skew).Position;
        draft.Begin(shear, 10);
        draft.Drag(shear + new Vector(0, 4), false);
        draft.End();
        draft.Skew.ShouldBe(30);
        var before = draft.Frame;
        draft.Begin(new(50, 50), 10);
        draft.End();
        draft.Frame.ShouldBe(before);
        draft.Cancel();
        draft.Active.ShouldBeFalse();
        doc.UndoManager.History.ShouldBeEmpty();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void ResizeMoveRotateAndSkewChangeOnlyTheDraft()
    {
        using var doc = Open();
        var draft = doc.ToolSelection.Drawing;
        void Drag(Point p, Point q)
        {
            draft.Begin(p, 10);
            draft.Drag(q, false);
            draft.End();
        }
        Drag(new(10, 10), new(29, 21));
        (draft.Width, draft.Height).ShouldBe((20, 12));
        Drag(new(30, 22), new(34, 25));
        (draft.Width, draft.Height).ShouldBe((24, 15));
        draft.Frame.At(-1, -1).ShouldBe(new Point(10, 10));
        var center = draft.Frame.Center;
        Drag(center, center + new Vector(2, 1));
        draft.Frame.At(-1, -1).ShouldBe(new Point(12, 11));
        Point Knob(Grip grip) => draft.Handles(10).Single(h => h.Kind == grip).Position;
        Drag(Knob(Grip.Rotate), draft.Frame.Center + new Vector(10, 0));
        draft.Rotation.ShouldBe(90);
        var skew = Knob(Grip.Skew);
        Drag(skew, skew + new Vector(0, 7.5));
        draft.Skew.ShouldBe(45);
        var fixedCorner = draft.Frame.At(-1, -1);
        var corner = draft.Frame.At(1, 1);
        Drag(corner, corner + draft.Frame.Transform(3, 2));
        ((Vector)(draft.Frame.At(-1, -1) - fixedCorner)).Length.ShouldBeLessThan(.0001);
        (draft.Width, draft.Height).ShouldBe((27, 17));
        doc.UndoManager.History.ShouldBeEmpty();
        doc.ToolSelection.SelectTool("Brush");
        draft.Active.ShouldBeFalse();
        doc.IsModified.ShouldBeFalse();
    }

    [Test, MatrixDataSource, TestExecutor<HeadlessExecutor>]
    public void PreviewAndApplyMatchOneUndoEntry([Matrix] Figure kind,
        [Matrix(true, false)] bool filled)
    {
        using var doc = Open();
        var tools = doc.ToolSelection;
        var draft = tools.Drawing;
        draft.Kind = kind;
        if (draft.IsQr) draft.QrText = "TEdit";
        if (kind == Figure.Polygon) draft.Parameter = 5;
        draft.Filled = filled;
        draft.Begin(new(17, 19), 8);
        draft.Drag(draft.IsQr ? new(50, 52) : new(39, 44), false);
        draft.End();
        draft.Rotation = 32;
        draft.Skew = -17;
        var first = draft.Footprint(doc);
        tools.Brush.Width = tools.Brush.Height = 7;
        var expected = draft.Footprint(doc);
        if (draft.UsesBrush) expected.Count.ShouldBeGreaterThan(first.Count);
        else expected.Count.ShouldBe(first.Count);
        if (kind is Figure.Rectangle or Figure.Ellipse or Figure.Polygon)
            expected.Contains(28, 31).ShouldBe(filled);
        doc.Selection.SetRegion(SelectionRegion.FromPredicate(new(0, 0, 64, 64), (x, y) => x != 29));
        tools.MaskSettings.WallMaskMode = MaskMode.Match;
        tools.MaskSettings.WallMaskValue = 1;
        for (int x = 0; x < 64; x++)
        for (int y = 0; y < 64; y++)
            if (y != 34) doc.World.Tiles[x, y].Wall = 1;
        int notifications = 0;
        doc.TilesChanged += (_, _, _, _) => notifications++;
        draft.Apply(doc);
        notifications.ShouldBe(1);
        draft.Active.ShouldBeFalse();
        doc.UndoManager.History.ShouldHaveSingleItem();
        doc.Selection.IsActive.ShouldBeTrue();
        for (int x = 0; x < 64; x++)
        for (int y = 0; y < 64; y++)
            doc.World.Tiles[x, y].IsActive.ShouldBe(expected.Contains(x, y) && x != 29 && y != 34);
        doc.NavigateHistory(0);
        doc.World.Tiles.Cast<Tile>().Any(t => t.IsActive).ShouldBeFalse();
        doc.NavigateHistory(1);
        doc.World.Tiles.Cast<Tile>().Any(t => t.IsActive).ShouldBeTrue();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void StampsMatchTheFullBrushAcrossClippedDiagonalSegments()
    {
        using var doc = Open();
        var brush = doc.ToolSelection.Brush;
        brush.Width = brush.Height = 11;
        brush.Shape = BrushShape.Triangle;
        brush.Rotation = 23;
        brush.FlipHorizontal = true;
        var clip = new RectangleInt32(0, 0, 64, 64);
        Vector2Int32[] points = [new(-3, 5), new(40, 45), new(27, 23), new(8, 4)];
        var area = SelectionRegion.BrushOutline(points, brush, clip);
        var expected = new HashSet<Vector2Int32>();
        var stamp = new List<Vector2Int32>();
        for (int i = 0; i < points.Length; i++)
        foreach (var p in Shape.DrawLineThin(points[i], points[(i + 1) % points.Length]))
        {
            brush.StampOffsets(p, stamp);
            foreach (var v in stamp) if (clip.Contains(v)) expected.Add(v);
        }
        area.Count.ShouldBe(expected.Count);
        expected.All(p => area.Contains(p.X, p.Y)).ShouldBeTrue();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void NumericAdjustmentIsOneHistoryStepAndSupportsIrregularRegions()
    {
        using var doc = Open();
        var opts = doc.Session.Tools.Selection;
        doc.Selection.SetRectangle(new(10, 10), new(14, 14));
        opts.Adjustment = 3;
        opts.Apply(doc.Session, SelectionAction.Grow);
        doc.Selection.Count.ShouldBe(121);
        opts.Apply(doc.Session, SelectionAction.Shrink);
        doc.Selection.Count.ShouldBe(25);
        doc.NavigateHistory(1);
        doc.Selection.Count.ShouldBe(121);
        doc.Selection.SetRegion(SelectionRegion.FromPredicate(new(10, 10, 11, 11), (x, y) => x != 15 || y != 15));
        opts.Apply(doc.Session, SelectionAction.Grow);
        doc.Selection.Count.ShouldBe(17 * 17);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void EveryBrushHasALabeledFigureAndParametersSurviveSwitching()
    {
        var kinds = Enum.GetValues<Figure>();
        foreach (var tip in Enum.GetValues<BrushShape>())
        {
            var kind = tip switch
            {
                BrushShape.Round => Figure.Ellipse,
                BrushShape.Square => Figure.Rectangle,
                _ => Enum.Parse<Figure>(tip.ToString())
            };
            kinds.ShouldContain(kind);
        }
        foreach (var kind in kinds)
        {
            ToolOptions.Label(kind).ShouldNotBe(TEdit.Properties.Language.common_none);
            var frame = new ShapeFrame(new(12, 12), 1, 1, 45, -40);
            foreach (var path in frame.Paths(kind, kind.Parameter().Default))
                path.All(p => p == new Vector2Int32(12, 12)).ShouldBeTrue();
        }
        var draft = new ShapeDraft { Kind = Figure.Star, Parameter = 7 };
        draft.Kind = Figure.Cog;
        draft.Parameter.ShouldBe(10);
        draft.Kind = Figure.Star;
        draft.Parameter.ShouldBe(7);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void HolesAndOpenStrokesDoNotAcquireExtraTiles()
    {
        using var doc = Open();
        var draft = doc.ToolSelection.Drawing;
        doc.ToolSelection.Brush.Width = doc.ToolSelection.Brush.Height = 1;
        draft.Begin(new(10, 10), 8);
        draft.Drag(new(50, 50), false);
        draft.End();
        draft.Filled = true;
        foreach (var kind in new[] { Figure.Cog, Figure.Donut, Figure.Crescent })
        {
            draft.Kind = kind;
            draft.Footprint(doc).Contains(30, 30).ShouldBeFalse();
        }
        draft.Kind = Figure.Pie;
        draft.Parameter = 5;
        draft.Footprint(doc).Bounds.Width.ShouldBeLessThan(5);
        draft.Paths.Single()[0].ShouldBe(new Vector2Int32(30, 30));
        draft.Kind = Figure.Cross;
        draft.Footprint(doc).Count.ShouldBe(81);
        draft.Kind = Figure.Spiral;
        var line = draft.Paths.Single();
        var expected = line.Zip(line.Skip(1), Shape.DrawLineThin).SelectMany(x => x).ToHashSet();
        draft.Footprint(doc).Count.ShouldBe(expected.Count);
        foreach (var p in expected) draft.Footprint(doc).Contains(p.X, p.Y).ShouldBeTrue();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void QrCodeNeedsTextAndRoomForWholeModules()
    {
        using var doc = Open();
        var draft = doc.ToolSelection.Drawing;
        draft.Kind = Figure.QrCode;
        draft.Begin(new(0, 0), 8);
        draft.End();
        draft.Ready.ShouldBeFalse();
        draft.QrText = "TEdit";
        draft.Ready.ShouldBeFalse();
        draft.Apply(doc);
        doc.UndoManager.History.ShouldBeEmpty();
        draft.Cancel();
        draft.Width = draft.Height = 58;
        draft.Begin(new(0, 0), 8);
        draft.End();
        draft.Ready.ShouldBeTrue();
        var qr = draft.Footprint(doc);
        qr.Bounds.ShouldBe(new RectangleInt32(8, 8, 42, 42));
        for (int i = 0; i < 58; i++)
        for (int j = 0; j < 58; j++)
            qr.Contains(i, j).ShouldBe(qr.Contains(i & ~1, j & ~1));
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void ModdedMasksRejectReassignedIdsAndVanillaWorlds()
    {
        using var doc = Open();
        const ushort id = 30000;
        var tools = doc.ToolSelection;
        doc.World.TwldData = new()
        {
            TileMap = [new() { ModName = "First", Name = "Brick" }],
            VirtualTileIdToMapIndex = { [id] = 0 }
        };
        tools.MaskSettings.TileMaskMode = MaskMode.Match;
        tools.MaskSettings.TileMaskValue = id;
        tools.Library.Save("Mod", true).ShouldBeTrue();
        var entry = tools.Library.Saved.Single();
        tools.ClearMasks();
        tools.Library.Load(entry).ShouldBeTrue();
        tools.ClearMasks();
        doc.World.TwldData.TileMap[0].ModName = "Second";
        tools.Library.Load(entry).ShouldBeFalse();
        doc.World.TwldData = null;
        tools.Library.Load(entry).ShouldBeFalse();
        tools.MaskSettings.AllMasksOff.ShouldBeTrue();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void MissingSecondaryBlocksApplyAndWirePresetsIgnoreInactiveMaterials()
    {
        using var doc = Open();
        var tools = doc.ToolSelection;
        var brush = BrushPreset.Capture(tools) with { Materials = new("Missing/Tile", null) };
        tools.Library.Restore(new PalettePreferences(brush, [], []));
        var draft = tools.Drawing;
        draft.Filled = true;
        draft.UseSecondary = true;
        draft.Begin(new(5, 5), 8);
        draft.End();
        tools.CanApplyShape.ShouldBeFalse();
        draft.Apply(doc);
        doc.UndoManager.History.ShouldBeEmpty();
        draft.UseSecondary = false;
        tools.CanApplyShape.ShouldBeTrue();
        tools.TilePicker.Tile = 30000;
        tools.TilePicker.TileStyleActive = false;
        tools.TilePicker.WallStyleActive = true;
        tools.Library.Save("Wall", false).ShouldBeTrue();
        tools.MaskSettings.TileMaskMode = MaskMode.Empty;
        tools.MaskSettings.TileMaskValue = 30000;
        tools.Library.Save("Empty", true).ShouldBeTrue();
        tools.TilePicker.PaintMode = PaintMode.Wire;
        tools.Library.Save("Red", false).ShouldBeTrue();
        tools.TilePicker.PaintMode = PaintMode.TileAndWall;
        tools.TilePicker.Tile = 1;
        tools.Library.Load(tools.Library.Saved[0]).ShouldBeTrue();
        tools.TilePicker.Tile.ShouldBe(1);
        tools.TilePicker.PaintMode.ShouldBe(PaintMode.Wire);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void UnchangedInteriorDoesNotAddTheSecondaryToRecent()
    {
        using var doc = Open();
        var tools = doc.ToolSelection;
        tools.TilePicker.Tile = 0;
        tools.Library.SetSecondary().ShouldBeTrue();
        tools.TilePicker.Tile = 1;
        tools.Drawing.UseSecondary = true;
        tools.Drawing.Begin(new(10, 10), 8);
        tools.Drawing.End();
        var background = tools.Drawing.Background(doc);
        foreach (var (x, y, width) in background.Runs(background.Bounds))
        for (int i = 0; i < width; i++)
            WorldEditor.ApplyMaterial(ref doc.World.Tiles[x + i, y], 0, null);
        tools.Drawing.Apply(doc);
        tools.Library.Recent.ShouldHaveSingleItem();
        tools.Library.Recent.Single().Brush!.Paint.Tile.ShouldBe(1);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void ClippedOutlineRecordsOnlySecondaryBrush()
    {
        using var doc = Open();
        var tools = doc.ToolSelection;
        tools.TilePicker.Tile = 0;
        tools.Library.SetSecondary().ShouldBeTrue();
        tools.TilePicker.Tile = 1;
        tools.Drawing.UseSecondary = true;
        tools.Drawing.Begin(new(10, 10), 8);
        tools.Drawing.End();
        doc.Selection.SetRegion(SelectionRegion.Rectangle(new(16, 14, 2, 2)));
        tools.Drawing.Apply(doc);
        tools.Library.Recent.ShouldHaveSingleItem();
        tools.Library.Recent.Single().Brush!.Paint.Tile.ShouldBe(0);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void RecentBrushRequiresACommittedStrokeAndIgnoresSwaps()
    {
        using var doc = Open();
        var tools = doc.ToolSelection;
        tools.Library.SetSecondary().ShouldBeTrue();
        tools.Library.Swap();
        tools.SelectTool("Brush");
        var brush = tools.ActiveTool.ShouldBeOfType<Editor.BrushTool>();
        tools.MaskSettings.WallMaskMode = MaskMode.Match;
        tools.MaskSettings.WallMaskValue = 1;
        brush.Start(doc.WorldEditor, new(8, 8), true, false);
        brush.Finish();
        tools.Library.Recent.ShouldBeEmpty();
        tools.ClearMasks();
        brush.Start(doc.WorldEditor, new(9, 9), true, false);
        tools.TilePicker.Tile = 0;
        brush.Finish();
        tools.Library.Recent.ShouldHaveSingleItem();
        tools.Library.Recent[0].Brush!.Paint.Tile.ShouldBe(1);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void PreviewUsesTheSelectedBlockOrWallAndTracksBothBrushes()
    {
        using var doc = Open();
        var tools = doc.ToolSelection;
        var draft = tools.Drawing;
        draft.Begin(new(8, 8), 8);
        draft.Drag(new(50, 50), false);
        draft.End();
        var first = draft.Footprint(doc);
        tools.ShapeThickness = 7;
        (tools.Brush.Width, tools.Brush.Height).ShouldBe((7, 7));
        draft.Footprint(doc).Count.ShouldBeGreaterThan(first.Count);
        tools.TilePicker.TilePaintActive = true;
        tools.TilePicker.TileColor = 4;
        tools.Library.SetSecondary().ShouldBeTrue();
        var secondary = ShapePreview.Sample(tools.Library.Secondary!.Paint)!.Value;
        secondary.IsActive.ShouldBeTrue();
        ((int)secondary.Type).ShouldBe(1);
        ((int)secondary.TileColor).ShouldBe(4);
        tools.TilePicker.TileStyleActive = false;
        tools.TilePicker.WallStyleActive = true;
        tools.TilePicker.Wall = 2;
        var wall = ShapePreview.Sample(BrushPreset.Capture(tools).Paint)!.Value;
        wall.IsActive.ShouldBeFalse();
        ((int)wall.Wall).ShouldBe(2);
        tools.TilePicker.IsEraser = true;
        ShapePreview.Sample(BrushPreset.Capture(tools).Paint).ShouldBeNull();
        doc.World.Tiles.Cast<Tile>().Any(t => t.IsActive || t.Wall != 0).ShouldBeFalse();
        doc.UndoManager.History.ShouldBeEmpty();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void SavedBrushAndAdvancedMaskRoundTripSeparately()
    {
        using var doc = Open();
        var tools = doc.ToolSelection;
        var library = tools.Library;
        tools.MaskSettings.SetFromTile(new Tile { IsActive = true, Type = 1, WireRed = true, LiquidAmount = 42 });
        var expected = MaskSnapshot.Capture(tools.MaskSettings, doc.World);
        library.Save("Exact", true).ShouldBeTrue();
        library.Save("Stone", false).ShouldBeTrue();
        library.SetSecondary().ShouldBeTrue();
        tools.TilePicker.Tile = 0;
        tools.Brush.Width = 11;
        library.Swap();
        tools.TilePicker.Tile.ShouldBe(1);
        tools.Brush.Width.ShouldBe(3);
        library.Secondary!.Paint.Tile.ShouldBe(0);
        library.Secondary.Tip.Width.ShouldBe(11);
        MaskSnapshot.Capture(tools.MaskSettings, doc.World).ShouldBe(expected);
        for (int i = 1; i < 15; i++)
        {
            tools.Brush.Width = i;
            library.RecordEdit();
            library.RecordEdit();
        }
        var settings = new TEdit5.Services.EditorPreferences();
        tools.CapturePreferences(settings);
        var type = TEdit5.Services.EditorJsonContext.Default.EditorPreferences;
        var json = System.Text.Json.JsonSerializer.Serialize(settings, type);
        using var other = Open();
        var restored = other.ToolSelection;
        restored.RestorePreferences(System.Text.Json.JsonSerializer.Deserialize(json, type)!);
        restored.Library.Recent.Count.ShouldBe(10);
        restored.Library.Recent[0].Brush!.Tip.Width.ShouldBe(14);
        restored.Library.Recent[0].Mask.ShouldBe(expected);
        restored.Library.Secondary.ShouldBe(library.Secondary);
        restored.Library.Load(restored.Library.Saved[1]).ShouldBeTrue();
        restored.Library.Load(restored.Library.Saved[0]).ShouldBeTrue();
        restored.Brush.Width.ShouldBe(3);
        MaskSnapshot.Capture(restored.MaskSettings, other.World).ShouldBe(expected);
        var invalid = library.Secondary with { Materials = new("Different/Tile", null) };
        restored.Library.SetSecondary(invalid).ShouldBeFalse();
        restored.Library.Secondary.ShouldBe(library.Secondary);
    }

    [Test, MatrixDataSource, TestExecutor<HeadlessExecutor>]
    public void SecondaryFillsAreDisjointAndUndoTogether([Matrix(Figure.QrCode, Figure.Donut, Figure.Rectangle)] Figure kind)
    {
        using var doc = Open();
        var tools = doc.ToolSelection;
        var draft = tools.Drawing;
        tools.TilePicker.Tile = 0;
        tools.Library.SetSecondary().ShouldBeTrue();
        tools.TilePicker.Tile = 1;
        draft.Kind = kind;
        draft.UseSecondary = true;
        draft.QrText = "TEdit";
        draft.Width = draft.Height = 58;
        draft.Begin(new(3, 3), 8);
        draft.End();
        var front = draft.Footprint(doc);
        var back = draft.Background(doc);
        front.Count.ShouldBeGreaterThan(0);
        back.Count.ShouldBeGreaterThan(0);
        front.Combine(back, SelectionCombine.Intersect).Count.ShouldBe(0);
        if (kind == Figure.QrCode)
        {
            (front.Count + back.Count).ShouldBe(58 * 58);
            back.Contains(3, 3).ShouldBeTrue();
        }
        if (kind == Figure.Donut) back.Contains(32, 32).ShouldBeFalse();
        doc.Selection.SetRegion(SelectionRegion.FromPredicate(new(0, 0, 64, 64), (x, y) => x != 13));
        tools.MaskSettings.WallMaskMode = MaskMode.Empty;
        for (int x = 0; x < 64; x++) doc.World.Tiles[x, 24].Wall = 1;
        draft.Apply(doc);
        doc.WorldEditor.TilePicker.ShouldBeSameAs(tools.TilePicker);
        tools.TilePicker.Tile.ShouldBe(1);
        doc.UndoManager.History.ShouldHaveSingleItem();
        tools.Library.Recent.Count.ShouldBe(2);
        tools.Library.Recent[0].Brush!.Paint.Tile.ShouldBe(1);
        tools.Library.Recent[1].Brush!.Paint.Tile.ShouldBe(0);
        for (int y = 0; y < 64; y++)
        for (int x = 0; x < 64; x++)
        {
            var tile = doc.World.Tiles[x, y];
            tile.IsActive.ShouldBe(x != 13 && y != 24 && (front.Contains(x, y) || back.Contains(x, y)));
            if (tile.IsActive) ((int)tile.Type).ShouldBe(front.Contains(x, y) ? 1 : 0);
        }
        doc.NavigateHistory(0);
        doc.World.Tiles.Cast<Tile>().Any(t => t.IsActive).ShouldBeFalse();
        doc.NavigateHistory(1);
        doc.World.Tiles.Cast<Tile>().Any(t => t.IsActive && t.Type == 1).ShouldBeTrue();
        doc.World.Tiles.Cast<Tile>().Any(t => t.IsActive && t.Type == 0).ShouldBeTrue();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void ClearingShortcutHintsRestoresLocalizedButtonLabels()
    {
        var strip = new SelectionModeStrip();
        var add = strip.Children.OfType<ToggleButton>().Single(b => Equals(b.Tag, SelectionCombine.Add));
        var label = ToolOptions.Label(SelectionCombine.Add);
        strip.Hints = new Dictionary<SelectionCombine, string> { [SelectionCombine.Add] = "Shift+LeftClick" };
        ToolTip.GetTip(add).ShouldBe($"{label}  Shift+LeftClick");
        strip.Hints = null;
        ToolTip.GetTip(add).ShouldBe(label);
    }

    [Test, MatrixDataSource, TestExecutor<HeadlessExecutor>]
    public async Task HoldOpensToolMenuWithoutActivatingTheTool([Matrix("Selection", "Shape")] string name)
    {
        using var doc = Open();
        var tools = doc.ToolSelection;
        tools.SelectTool("Brush");
        var rail = new ToolSelectorView { Width = 40, Height = 460, DataContext = tools };
        var window = new Window { Width = 480, Height = 540, Content = rail };
        window.Show();
        try
        {
            var button = rail.GetVisualDescendants().OfType<ToolRailButton>()
                .Single(b => (b.CommandParameter as IMouseTool)?.Name == name);
            var center = button.TranslatePoint(new Point(15, 15), window)!.Value;
            var menu = button.ContextFlyout!;
            window.MouseMove(center);
            window.MouseDown(center, MouseButton.Left);
            button.IsPressed.ShouldBeTrue();
            menu.IsOpen.ShouldBeFalse();
            for (int i = 0; i < 60 && !menu.IsOpen; i++) await Task.Delay(20);
            menu.IsOpen.ShouldBeTrue();
            window.MouseUp(center, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            button.IsPressed.ShouldBeFalse();
            tools.ActiveToolName.ShouldBe("Brush");
            menu.IsOpen.ShouldBeTrue();
            menu.Hide();
            Dispatcher.UIThread.RunJobs();

            window.MouseDown(center, MouseButton.Left);
            window.MouseUp(center, MouseButton.Left);
            tools.ActiveToolName.ShouldBe(name);
            await Task.Delay(600);
            menu.IsOpen.ShouldBeFalse();

            window.MouseDown(center, MouseButton.Left);
            var outside = center + new Vector(40, 0);
            window.MouseMove(outside);
            await Task.Delay(600);
            menu.IsOpen.ShouldBeFalse();
            window.MouseUp(outside, MouseButton.Left);
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void RailFlyoutsRememberSeparateKindsAndModeButtonsChangeSelection()
    {
        using var doc = Open();
        var tools = doc.ToolSelection;
        var rail = new ToolSelectorView { Width = 40, Height = 460 };
        var strip = new ContextStripView();
        var window = new Window { Width = 850, Height = 650, DataContext = tools,
            Content = new StackPanel { Children = { strip, rail } } };
        window.Show();
        try
        {
            void Pick(string name, Enum kind)
            {
                var button = rail.GetVisualDescendants().OfType<Button>().Single(b => (b.CommandParameter as IMouseTool)?.Name == name);
                var position = button.TranslatePoint(new Point(27, 27), window)!.Value;
                window.MouseMove(position);
                window.MouseDown(position, MouseButton.Left);
                window.MouseUp(position, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                var menu = button.ContextFlyout!;
                menu.IsOpen.ShouldBeTrue();
                if (menu is Flyout palette)
                {
                    var grid = ((ScrollViewer)palette.Content!).Content.ShouldBeOfType<UniformGrid>();
                    grid.Columns.ShouldBe(2);
                    grid.Children.Count.ShouldBe(Enum.GetValues<Figure>().Length);
                    var item = grid.Children.OfType<ToggleButton>().Single(i => Equals(i.Tag, kind));
                    item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                }
                else
                {
                    var item = ((MenuFlyout)menu).Items.OfType<MenuItem>().Single(i => Equals(i.Tag, kind));
                    item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
                }
                menu.Hide();
                Dispatcher.UIThread.RunJobs();
                tools.ActiveToolName.ShouldBe(name);
            }
            Pick("Selection", SelectionShape.Lasso);
            Pick("Shape", Figure.Polygon);
            window.UpdateLayout();
            var thickness = strip.FindControl<NumericUpDown>("ShapeThickness")!;
            thickness.Value = 6;
            (tools.Brush.Width, tools.Brush.Height).ShouldBe((6, 6));
            tools.Brush.IsLocked = false;
            tools.Brush.Width = 9;
            thickness.Value.ShouldBeNull();
            tools.Brush.Height.ShouldBe(6);
            thickness.Value = 9;
            (tools.Brush.Width, tools.Brush.Height).ShouldBe((9, 9));
            thickness.IsEffectivelyVisible.ShouldBeTrue();
            var presets = strip.FindControl<Button>("ShapePresets")!;
            var menu = presets.Flyout.ShouldBeOfType<Flyout>();
            menu.ShowAt(presets);
            Dispatcher.UIThread.RunJobs();
            var panel = menu.Content.ShouldBeOfType<BrushLibraryView>();
            panel.FindControl<TextBox>("PresetName")!.Text = "Test";
            panel.FindControl<Button>("SaveBrush")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            tools.Library.Saved.ShouldHaveSingleItem();
            menu.Hide();
            tools.Drawing.Filled = true;
            thickness.IsEffectivelyVisible.ShouldBeFalse();
            tools.Drawing.Kind = Figure.Pie;
            tools.Drawing.Parameter.ShouldBe(270);
            tools.Drawing.Kind = Figure.Spiral;
            tools.Drawing.Parameter.ShouldBe(3);
            thickness.IsEffectivelyVisible.ShouldBeTrue();
            tools.Drawing.Kind = Figure.Polygon;
            tools.SelectTool("Selection");
            tools.Drawing.Kind.ShouldBe(Figure.Polygon);
            tools.Settings.Selection.Shape.ShouldBe(SelectionShape.Lasso);
            window.UpdateLayout();
            var modes = strip.FindControl<SelectionModeStrip>("SelectionModePicker")!;
            foreach (var button in modes.Children.OfType<ToggleButton>())
            {
                var center = button.TranslatePoint(new Point(15, 12), window)!.Value;
                window.MouseMove(center);
                window.MouseDown(center, MouseButton.Left);
                window.MouseUp(center, MouseButton.Left);
                tools.Settings.Selection.Combine.ShouldBe((SelectionCombine)button.Tag!);
                button.IsChecked.ShouldBe(true);
            }
        }
        finally { window.Close(); }
    }
}
