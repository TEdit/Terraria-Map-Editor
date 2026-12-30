using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using TEdit5.Services;
using TEdit.Editor;
using TEdit.Editor.Clipboard;
using TEdit.Editor.Search;
using TEdit5.ViewModels.Tools;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.OpenGL;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TEdit5.Controls;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Inspect;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using TEdit5.Controls.WorldRenderEngine;

namespace TEdit5.RenderSpike;

internal static class Checks
{
    // Exercise the shipping DocumentView and its actual focus and redraw hooks.
    public static void VerifyEditor(Window window, Control host, DocumentViewModel doc)
    {
        window.Loaded += (_, _) =>
        {
            var view = host.GetVisualDescendants().OfType<DesktopGlWorldRenderBox>().Single();
            if (!doc.CanFocus) throw new InvalidOperationException("Missing minimap focus attachment.");
            var model = (MainWindowViewModel)window.DataContext!;
            VerifyCamera(view, doc, model);
            int stage = 0;
            view.IsHitTestVisible = false;
            int stationary = 0;
            int[]? reference = null;
            view.FrameDrawn += (textured, count, gl, size, _) =>
            {
                if (stage < 0) return;
                var expected = DesktopGlSurface.FramebufferSize(view.Bounds.Size, window.RenderScaling);
                if (size != expected) throw new InvalidOperationException($"Viewport {size}, expected {expected}.");
                if (stage is 0 or 1)
                {
                    // Allow two frames for the WPF neighbor UV cache to settle. Readback is test-only.
                    if (++stationary > 2)
                    {
                        var pixels = ReadFrame(gl, size);
                        reference ??= pixels;
                        if (!pixels.AsSpan().SequenceEqual(reference))
                            throw new InvalidOperationException($"Stationary frame {stationary} changed at {size}.");
                    }
                    if (stationary < 10)
                    {
                        if (stage == 1 && stationary == 5)
                        {
                            // The picker version must not change the textured framebuffer.
                            Dispatcher.UIThread.Post(() => model.SpecificContentVersion = "1.2.4.1");
                        }
                        Dispatcher.UIThread.Post(view.RequestNextFrameRendering);
                        return;
                    }
                    Console.WriteLine($"8 identical stationary frames at {size}, scale {window.RenderScaling}, textured={textured}.");
                    stationary = 0;
                    reference = null;
                }
                Console.WriteLine($"Editor frame {stage}, textured={textured}, sprites={count}");
                if (count == 0 || (stage is 0 or 4 && textured))
                    throw new InvalidOperationException("Unexpected editor draw.");
                int current = stage;
                stage = -1;
                Dispatcher.UIThread.Post(async () =>
                {
                    stage = current + 1;
                    if (stage == 1)
                    {
                        doc.Layers.ShowTextures = true;
                        doc.Zoom = 400;
                        doc.RequestZoom(1, false);
                        if (doc.Zoom != 800) throw new InvalidOperationException("Zoom command failed.");
                        doc.RequestFocus(doc.World.TilesWide / 2, doc.World.TilesHigh / 2);
                    }
                    else if (stage == 2)
                    {
                        if (TEdit.Configuration.ContentVersionFilter.SelectedVersion != "1.2.4.1")
                            throw new InvalidOperationException("Picker version did not change during frame comparison.");
                        // No other invalidation. An idle viewport must wake on source readiness.
                        AppTextures.Refresh();
                    }
                    else if (stage == 3)
                    {
                        doc.Inspection.Filter = new FilterOptions(new WorldQuery([]), false, .5, .75,
                            FilterBackground.Normal, 0, false);
                        doc.Inspection.IsFilterEnabled = true;
                    }
                    else if (stage == 4)
                    {
                        doc.Inspection.IsFilterEnabled = false;
                        doc.Layers.ShowTextures = false;
                        doc.Layers.ShowWorldBorder = true;
                        doc.Layers.ShowNbtOverlay = true;
                        doc.Layers.ShowBuffRadii = true;
                        doc.NotifyRegion(doc.World.TilesWide / 2, doc.World.TilesHigh / 2);
                    }
                    else
                    {
                        stage = -1;
                        model.SpecificContentVersion = TEdit.Configuration.ContentVersionFilter.Latest;
                        await VerifyMinimap(window, doc);
                        await VerifyTools(view, doc);
                        await VerifyExports(doc);
                        await VerifyCatalog(view, doc);
                        Console.WriteLine("Editor viewport, zoom, focus, filter and layer redraw checks passed.");
                        // The check uses an in-memory fixture. Discard its edits without a save prompt.
                        if (doc.IsModified) doc.Session.MarkSaved(doc.FilePath!);
                        window.Close();
                    }
                });
            };
            doc.Layers.ShowTextures = false;
            doc.RequestFocus(doc.World.SpawnX, doc.World.SpawnY);
        };
    }

    private static void VerifyCamera(DesktopGlWorldRenderBox view, DocumentViewModel doc, MainWindowViewModel model)
    {
        void AssertCamera(double x, double y, double zoom)
        {
            var camera = System.Text.Json.JsonSerializer.SerializeToElement(doc.GetMapView!());
            if (Math.Abs(camera.GetProperty("centerX").GetDouble() - x) > .001 ||
                Math.Abs(camera.GetProperty("centerY").GetDouble() - y) > .001 ||
                camera.GetProperty("zoom").GetDouble() != zoom)
                throw new InvalidOperationException($"Unexpected restored camera {camera}, expected {x},{y} at {zoom}.");
        }

        AssertCamera(10 + view.Bounds.Width / 2.25, 20 + view.Bounds.Height / 2.25, 1.125);
        var directory = Directory.CreateTempSubdirectory("TEdit5-camera-");
        try
        {
            var file = Path.Combine(directory.FullName, "worldViewState.json");
            var first = Path.Combine(directory.FullName, "first.wld");
            var second = Path.Combine(directory.FullName, "second.wld");
            view.DataContext = null;
            if (doc.SaveCamera != null) throw new InvalidOperationException("Stale camera callback.");
            doc.WorldViews = new WorldViewStateStore(file);
            doc.FilePath = first;
            doc.Zoom = 100;
            model.LockToWorldVersion = false;
            model.SpecificContentVersion = "1.4.3.6";
            if (doc.WorldViews.GetState(first) is not { Zoom: 0 })
                throw new InvalidOperationException("Expected a picker-only state.");
            view.ClearValue(Avalonia.StyledElement.DataContextProperty);
            AssertCamera(doc.World.SpawnX + .5, doc.World.SpawnY + .5, 1);

            int x = doc.World.TilesWide / 2, y = doc.World.TilesHigh / 2;
            doc.SetMapView!(x, y, .125f);
            doc.MarkSaved(second);
            model.SpecificContentVersion = "1.3.5.3";
            AssertCamera(x, y, .125);
            var saved = new WorldViewStateStore(file);
            if (saved.GetState(first) is not { Zoom: .125f, ContentVersion.SpecificVersion: "1.4.3.6" } ||
                saved.GetState(second) is not { Zoom: .125f, ContentVersion.SpecificVersion: "1.3.5.3" })
                throw new InvalidOperationException("Save As lost a camera or picker version.");

            doc.SetMapView!(x, y, 4.25f);
            doc.MarkSaved(second);
            if (new WorldViewStateStore(file).GetState(second) is not { Zoom: 4.25f, ContentVersion.SpecificVersion: "1.3.5.3" })
                throw new InvalidOperationException("Same-path save lost the camera or picker version.");
            doc.SetMapView!(x, y, 3.125f);
            doc.SaveCamera!();
            if (new WorldViewStateStore(file).GetState(second)?.Zoom != 3.125f)
                throw new InvalidOperationException("Autosave camera callback did not persist the view.");
            doc.SetMapView!(x + 1, y + 2, 8.75f);
            view.DataContext = null;
            if (doc.SaveCamera != null) throw new InvalidOperationException("Stale camera callback.");
            doc.WorldViews = new WorldViewStateStore(file);
            view.ClearValue(Avalonia.StyledElement.DataContextProperty);
            AssertCamera(x + 1, y + 2, 8.75);
            if (doc.WorldViews.GetContentVersion(second)?.SpecificVersion != "1.3.5.3")
                throw new InvalidOperationException("Saving camera lost the picker version.");
            Console.WriteLine("Initial camera, picker-only spawn, Save As and on-disk camera restore passed.");
        }
        finally
        {
            doc.WorldViews = model.Preferences.WorldViews;
            doc.FilePath = null;
            doc.Zoom = 100;
            directory.Delete(recursive: true);
        }
    }

    private static async Task VerifyMinimap(Window window, DocumentViewModel doc)
    {
        var palette = await WorldPalettes.GetAsync(TEdit.ViewModel.PixelMapColorMode.Minimap);
        if (palette == null || palette.Tiles[0].Color is not { R: 151, G: 107, B: 75, A: 255 } ||
            palette.Walls[1].Color is not { R: 52, G: 52, B: 52, A: 255 })
            throw new InvalidOperationException("Minimap palette mismatch for unpainted dirt or stone wall.");
        var map = window.GetVisualDescendants().OfType<SkiaMinimapRenderBox>().Single();
        using var pointer = new Pointer(122, PointerType.Mouse, true);
        var pressed = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
        foreach (double fraction in new[] { .25, .5 })
        {
            var point = new Avalonia.Point(map.Bounds.Width * fraction, map.Bounds.Height * fraction);
            var position = Avalonia.VisualExtensions.TranslatePoint(map, point, window)!.Value;
            if (fraction == .25)
                map.RaiseEvent(new PointerPressedEventArgs(map, pointer, window, position, 1, pressed, KeyModifiers.None));
            else
                map.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, map, pointer, window,
                    position, 2, pressed, KeyModifiers.None));
            var camera = System.Text.Json.JsonSerializer.SerializeToElement(doc.GetMapView!());
            if (camera.GetProperty("centerX").GetDouble() != (int)(fraction * doc.World.TilesWide) + .5 ||
                camera.GetProperty("centerY").GetDouble() != (int)(fraction * doc.World.TilesHigh) + .5)
                throw new InvalidOperationException($"Minimap navigation failed at {fraction} with camera {camera}.");
        }
        pointer.Capture(null);
        Console.WriteLine("Minimap click and captured drag matched the camera.");
    }

    private static async Task VerifyTools(DesktopGlWorldRenderBox view, DocumentViewModel doc)
    {
        var tools = doc.ToolSelection;
        var center = new Avalonia.Point(view.Bounds.Width / 2, view.Bounds.Height / 2);
        using var pointer = new Pointer(123, PointerType.Mouse, true);
        var root = TopLevel.GetTopLevel(view)!;
        var position = Avalonia.VisualExtensions.TranslatePoint(view, center, root)!.Value;
        view.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, view, pointer, root, position,
            1, new PointerPointProperties(), KeyModifiers.None));
        int x = doc.World.TilesWide / 2, y = doc.World.TilesHigh / 2;
        if (doc.CursorTileCoordinate != new Avalonia.Point(x, y))
            throw new InvalidOperationException($"Pointer {doc.CursorTileCoordinate} disagrees with camera center {x},{y}.");

        var preferences = ((MainWindowViewModel)root.DataContext!).Preferences;
        var saved = preferences.Shortcuts;
        try
        {
            preferences.Shortcuts = new()
            {
                ["editor.draw"] = ["MiddleClick"],
                ["editor.pan"] = ["LeftClick"],
                ["nav.zoom.in"] = []
            };
            var startZoom = doc.Zoom;
            view.RaiseEvent(new PointerWheelEventArgs(view, pointer, root, position, 2, new PointerPointProperties(),
                KeyModifiers.None, new Avalonia.Vector(0, 1)));
            if (doc.Zoom != startZoom) throw new InvalidOperationException("Unbound wheel action zoomed.");
            var left = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
            view.RaiseEvent(new PointerPressedEventArgs(view, pointer, root, position, 3, left, KeyModifiers.None));
            var end = position + new Avalonia.Vector(24, 16);
            view.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, view, pointer, root, end,
                4, left, KeyModifiers.None));
            view.RaiseEvent(new PointerReleasedEventArgs(view, pointer, root, end, 5,
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased),
                KeyModifiers.None, MouseButton.Left));
            var camera = System.Text.Json.JsonSerializer.SerializeToElement(doc.GetMapView!());
            if (pointer.Captured != null || camera.GetProperty("centerX").GetDouble() != x - 3 + .5 ||
                camera.GetProperty("centerY").GetDouble() != y - 2 + .5)
                throw new InvalidOperationException($"Remapped pan failed at {camera}.");
            Console.WriteLine("Remapped pan, release and unbound wheel checks passed.");
        }
        finally
        {
            preferences.Shortcuts = saved;
            doc.RequestFocus(x, y);
        }

        async Task<int[]> Snapshot()
        {
            var result = new TaskCompletionSource<int[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            void Read(bool _, int count, GlInterface gl, Avalonia.PixelSize size, WorldTextures textures) =>
                result.TrySetResult(ReadFrame(gl, size));
            view.FrameDrawn += Read;
            try
            {
                view.RequestNextFrameRendering();
                return await result.Task;
            }
            finally { view.FrameDrawn -= Read; }
        }

        SearchResults FindTile(int tx)
        {
            var tile = doc.World.Tiles[tx, y];
            var query = new WorldQuery([new QueryChoice(QueryCategory.Tiles, tile.IsActive ? tile.Type : -1, "test")]);
            return query.Find(doc.World, false, new TEdit.Geometry.RectangleInt32(tx, y, 1, 1));
        }

        var inspection = doc.Inspection;
        var first = FindTile(x);
        var second = FindTile(x + 4);
        if (!first.IsHighlighted(x, y) || !second.IsHighlighted(x + 4, y))
            throw new InvalidOperationException("Search fixture did not produce distinct hit positions.");
        var size = DesktopGlSurface.FramebufferSize(view.Bounds.Size, root.RenderScaling);
        int hit = size.Height / 2 * size.Width + size.Width / 2;
        foreach (bool textured in new[] { false, true })
        {
            doc.Layers.ShowTextures = textured;
            await Snapshot();
            var normal = await Snapshot();
            inspection.Results = first;
            var found = await Snapshot();
            if (normal[hit] != found[hit] || normal.AsSpan().SequenceEqual(found))
                throw new InvalidOperationException($"Find changed a hit or missed the background, textured={textured}.");
            inspection.Results = second;
            var moved = await Snapshot();
            if (moved[hit] == found[hit])
                throw new InvalidOperationException($"Find reused a stale hit mask, textured={textured}.");
            inspection.Results = new([], 0);
            var cleared = await Snapshot();
            if (!normal.AsSpan().SequenceEqual(cleared))
                throw new InvalidOperationException($"Find did not clear, textured={textured}.");

            inspection.Filter = new FilterOptions(new WorldQuery([]), true, .6, .75,
                FilterBackground.Custom, 0xffff00ff, false);
            inspection.IsFilterEnabled = true;
            var hidden = await Snapshot();
            inspection.Results = first;
            var overrideFrame = await Snapshot();
            inspection.Results = new([], 0);
            var restored = await Snapshot();
            if (hidden[hit] == normal[hit] || overrideFrame[hit] != normal[hit] || !hidden.AsSpan().SequenceEqual(restored))
                throw new InvalidOperationException($"Find failed to override and restore Hide, textured={textured}.");
            var masks = tools.MaskSettings;
            masks.TileMaskValue = doc.World.Tiles[x, y].IsActive ? doc.World.Tiles[x, y].Type : -1;
            masks.TileMaskMode = MaskMode.Match;
            doc.ShowMaskPreview = true;
            var matching = await Snapshot();
            if (matching[hit] != normal[hit])
                throw new InvalidOperationException($"Mask preview dimmed a match, textured={textured}.");
            masks.TileMaskMode = MaskMode.NotMatching;
            var excluded = await Snapshot();
            var repeated = await Snapshot();
            if (!excluded.AsSpan().SequenceEqual(repeated))
                throw new InvalidOperationException($"Changing a mask corrupted the first frame, textured={textured}.");
            if (excluded[hit] == normal[hit])
                throw new InvalidOperationException($"Mask preview kept stale settings, textured={textured}.");
            // Change an invisible layer so the brightness at the center depends only on the mask.
            masks.TileMaskMode = MaskMode.Match;
            var red = doc.World.Tiles[x, y].WireRed;
            masks.WireRedMaskMode = red ? MaskMode.Match : MaskMode.Empty;
            var wires = doc.Layers.ShowRedWires;
            doc.Layers.ShowRedWires = false;
            var beforeEdit = await Snapshot();
            var history = doc.UndoManager.CurrentIndex;
            doc.UndoManager.SaveTile(x, y);
            doc.World.Tiles[x, y].WireRed = !red;
            doc.NotifyRegion(x, y);
            doc.UndoManager.SaveUndo();
            var edited = await Snapshot();
            doc.NavigateHistory(history);
            var undone = await Snapshot();
            if (edited[hit] == beforeEdit[hit] || undone[hit] != beforeEdit[hit])
                throw new InvalidOperationException($"Mask preview missed an edit or undo, textured={textured}.");
            doc.Layers.ShowRedWires = wires;
            masks.ClearAll();
            var afterPreview = await Snapshot();
            if (doc.ShowMaskPreview || !hidden.AsSpan().SequenceEqual(afterPreview))
                throw new InvalidOperationException($"Mask preview failed to restore Hide, textured={textured}.");
            inspection.IsFilterEnabled = false;
            inspection.Filter = null;
        }
        doc.Layers.ShowTextures = false;
        Console.WriteLine("Pixel and textured Find, mask preview, edit, undo and Hide precedence passed.");

        await VerifySpritePreviews(doc, Snapshot);
        tools.SelectTool("Brush");
        tools.Brush.Width = tools.Brush.Height = 15;
        tools.Brush.Shape = BrushShape.Square;
        var square = await Snapshot();
        tools.Brush.Shape = BrushShape.Round;
        var round = await Snapshot();
        if (square.AsSpan().SequenceEqual(round)) throw new InvalidOperationException("Brush mask did not change.");
        doc.Layers.HighQualityBrushPreview = false;
        var simple = await Snapshot();
        if (simple.AsSpan().SequenceEqual(round)) throw new InvalidOperationException("Brush quality did not change.");
        doc.Layers.HighQualityBrushPreview = true;
        doc.Layers.GridSpacingX = 3;
        doc.Layers.GridSpacingY = 5;
        doc.Layers.GridOffsetX = -2;
        var grid = await Snapshot();
        if (grid.AsSpan().SequenceEqual(round)) throw new InvalidOperationException("Grid spacing did not change.");
        doc.Layers.GridOffsetX = 0;
        doc.Layers.GridSpacingX = doc.Layers.GridSpacingY = 1;
        tools.SelectTool("Pencil");
        tools.TilePicker.PaintMode = PaintMode.Wire;
        tools.SetWireMode90();
        var pencil = (TEdit5.Editor.PencilTool)tools.ActiveTool!;
        pencil.Start(doc.WorldEditor, new(x - 12, y - 8), true, false);
        pencil.Finish();
        var elbow = await Snapshot();
        tools.SetWireMode45();
        var diagonal = await Snapshot();
        if (elbow.AsSpan().SequenceEqual(diagonal)) throw new InvalidOperationException("Route mask did not change.");
        tools.CancelRoute();
        tools.SelectTool("Arrow");
        var offset = (int)Math.Ceiling(center.X / 8) + 3;
        var chest = doc.World.Chests.FirstOrDefault(c => c.X > offset && doc.World.ValidTileLocation(c.X, c.Y)
            && doc.World.Tiles[c.X, c.Y] is { IsActive: true, Type: 21 });
        if (chest != null)
        {
            void RightDrag(Avalonia.Point release)
            {
                var pressed = new PointerPointProperties(RawInputModifiers.RightMouseButton, PointerUpdateKind.RightButtonPressed);
                view.RaiseEvent(new PointerPressedEventArgs(view, pointer, root, position - new Avalonia.Vector(32, 0),
                    6, pressed, KeyModifiers.None));
                if (pointer.Captured != view || doc.Inspection.SelectedObject != null)
                    throw new InvalidOperationException("Arrow failed to start a pending inspection.");
                view.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, view, pointer, root, release,
                    7, pressed, KeyModifiers.None));
                view.RaiseEvent(new PointerReleasedEventArgs(view, pointer, root, release, 8,
                    new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.RightButtonReleased),
                    KeyModifiers.None, MouseButton.Right));
                if (pointer.Captured != null) throw new InvalidOperationException("Arrow kept capture after release.");
            }

            var previous = doc.Inspection.SelectedObject;
            try
            {
                preferences.Shortcuts = new();
                doc.Inspection.SelectedObject = null;
                // The same chest remains a valid world target just beyond the right edge of the viewport.
                doc.RequestFocus(chest.X - offset, chest.Y);
                RightDrag(position + new Avalonia.Vector(offset * 8, 0));
                if (doc.Inspection.SelectedObject != null)
                    throw new InvalidOperationException("Arrow inspected an off-screen chest.");
                doc.RequestFocus(chest.X, chest.Y);
                RightDrag(position);
                if (doc.Inspection.SelectedObject != chest)
                    throw new InvalidOperationException("Arrow missed the chest at the release location.");
                Console.WriteLine("Arrow right-drag destination and off-screen cancellation passed.");
            }
            finally
            {
                preferences.Shortcuts = saved;
                doc.Inspection.SelectedObject = previous;
                doc.RequestFocus(x, y);
            }
        }

        var buffer = new ClipboardBuffer(new(8, 6), true);
        buffer.Tiles[3, 2] = new TEdit.Terraria.Tile { Type = 1, IsActive = true };
        doc.Paste = new PasteViewModel(doc, buffer) { X = x, Y = y };
        var edge = PasteDrag.HitTest(doc.Paste, new Avalonia.Point(80, 60), new Avalonia.Point(x, y), 10, 1.25);
        new PasteDrag(x, y, 8, 6, x + 8, y + 6, edge.X, edge.Y).Move(doc.Paste, x + 12, y + 10);
        if (doc.Paste.Width != 12 || doc.Paste.Height != 10)
            throw new InvalidOperationException("Bottom right paste grip failed.");
        var pasteOptions = doc.Paste.Options;
        var savedOptions = (pasteOptions.PasteTiles, pasteOptions.PasteOverTiles);
        try
        {
            pasteOptions.PasteTiles = pasteOptions.PasteOverTiles = true;
            var withTiles = await Snapshot();
            pasteOptions.PasteTiles = false;
            var noTiles = await Snapshot();
            if (withTiles.AsSpan().SequenceEqual(noTiles)) throw new InvalidOperationException("Paste cache was stale.");
        }
        finally { (pasteOptions.PasteTiles, pasteOptions.PasteOverTiles) = savedOptions; }
        doc.Paste.Cancel();
        Console.WriteLine("Center pointer, square/round brush, 90/45 route and paste resize checks passed.");

        // Exercise the real click path on this in-memory fixture and undo both stamps.
        var stamp = new ClipboardBuffer(new(1, 1), true);
        ushort type = new ushort[] { 1, 0, 38 }.First(id => id != doc.World.Tiles[x, y].Type && id != doc.World.Tiles[x + 4, y].Type);
        stamp.Tiles[0, 0] = new TEdit.Terraria.Tile { Type = type, IsActive = true };
        var index = doc.UndoManager.CurrentIndex;
        doc.InstantPaste = true;
        doc.Paste = new PasteViewModel(doc, stamp);
        try
        {
            foreach (int stampOffset in new[] { 0, 4 })
            {
                var target = position + new Avalonia.Vector(stampOffset * 8, 0);
                view.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, view, pointer, root, target,
                    9, new PointerPointProperties(), KeyModifiers.None));
                if (doc.Paste?.X != x + stampOffset || doc.Paste.Y != y)
                    throw new InvalidOperationException("Instant paste preview did not follow the pointer.");
                var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                void Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
                {
                    if (args.PropertyName == nameof(doc.Operation) && doc.Operation == null) done.TrySetResult();
                }
                doc.PropertyChanged += Changed;
                try
                {
                    view.RaiseEvent(new PointerPressedEventArgs(view, pointer, root, target, 10,
                        new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
                        KeyModifiers.None));
                    await done.Task.WaitAsync(TimeSpan.FromSeconds(10));
                }
                finally { doc.PropertyChanged -= Changed; }
                if (doc.Paste == null || !doc.World.Tiles[x + stampOffset, y].IsActive || doc.World.Tiles[x + stampOffset, y].Type != type)
                    throw new InvalidOperationException("Click failed to stamp and retain the paste tool.");
            }
            view.RaiseEvent(new PointerPressedEventArgs(view, pointer, root, position, 11,
                new PointerPointProperties(RawInputModifiers.RightMouseButton, PointerUpdateKind.RightButtonPressed),
                KeyModifiers.None));
            if (doc.Paste != null || doc.UndoManager.CurrentIndex != index + 2)
                throw new InvalidOperationException("Repeat paste cancellation or undo grouping failed.");
        }
        finally
        {
            doc.InstantPaste = false;
            doc.Paste?.Cancel();
            doc.NavigateHistory(index);
        }
        Console.WriteLine("Instant preview, two stamps, cancellation and undo passed.");
    }

    private static async Task VerifySpritePreviews(DocumentViewModel doc, Func<Task<int[]>> snapshot)
    {
        var browser = doc.Inspection.GetSprites(doc);
        TEdit.Terraria.Objects.SpriteItem Style(int id, int u = -1, int v = -1) =>
            browser.Sheets.First(s => s.Tile == id).Styles.First(item =>
                (u < 0 || item.UV.X == u) && (v < 0 || item.UV.Y == v));

        async Task Check(TEdit.Terraria.Objects.SpriteItem sprite, int width, int height, int biome = -1, short[]? heights = null)
        {
            using var bitmap = await SpritePreviews.ThumbnailAsync(sprite, default, browser.Tile(sprite.Tile), biome, doc.World, heights);
            if (bitmap?.PixelSize != new Avalonia.PixelSize(width, height))
                throw new InvalidOperationException($"Sprite {sprite.Tile} biome {biome} expected {width}x{height}, got {bitmap?.PixelSize}.");
        }

        var painting = Style(242);
        await Check(painting, painting.SizeTiles.X * 16, painting.SizeTiles.Y * 16);
        var rows = Enumerable.Repeat((short)16, painting.SizeTiles.Y).ToArray();
        rows[0] -= 2;
        await Check(painting, painting.SizeTiles.X * 16, painting.SizeTiles.Y * 16 - 2, heights: rows);
        await Check(Style(751), 56, 46);
        await Check(Style(752), 36, 36); // The bundled 38x36 sheet clips the 36x38 source.
        await Check(Style(5, 22, 198), 80, 80);
        await Check(Style(5, 22, 198), 114, 96, 2);
        await Check(Style(5, 44, 198), 40, 40, 1);
        await Check(Style(323, 88), 80, 80, 0);
        await Check(Style(323, 88), 114, 98, 4);

        foreach (int id in new[] { 373, 374, 375, 461, 709 }) await Check(Style(id), 16, 16);
        foreach (int id in new[] { 597, 617 })
        {
            var a = Style(id, 0, 0);
            var b = Style(id, 54, 0);
            await Check(a, 48, 64);
            await Check(b, 48, 64);
            CheckLayers(id, 54);
            browser.SelectedStyle = a;
            var original = await snapshot();
            browser.SelectedStyle = b;
            var alternate = await snapshot();
            if (original.AsSpan().SequenceEqual(alternate))
                throw new InvalidOperationException($"Layered preview {id} ignored the selected style.");
        }
        Console.WriteLine("Pylon, relic and magic dropper crops and GPU style changes passed.");

        browser.SelectedStyle = Style(5, 22, 198);
        browser.AutoBiome = false;
        browser.SelectedBiomeIndex = 0;
        var forest = await snapshot();
        browser.SelectedBiomeIndex = 2;
        var jungle = await snapshot();
        if (doc.ToolSelection.ActiveToolName != "Sprite2" || forest.AsSpan().SequenceEqual(jungle))
            throw new InvalidOperationException("The tree placement preview ignored the selected biome.");
        browser.Clear();
        Console.WriteLine("Sprite cells, variable row heights, custom frames, canopy, branch, palm and GPU biome checks passed.");
    }

    private static void CheckLayers(int id, int u)
    {
        using var sheet = AppTextures.Open($"Tiles_{id}") ?? throw new InvalidOperationException("Missing base sheet.");
        using var extra = AppTextures.Open(id == 617 ? "Extra_198" : "Extra_181")
            ?? throw new InvalidOperationException("Missing preview overlay.");
        var pixels = SpritePreviews.LayeredPixels(id, u, 0) ?? throw new InvalidOperationException("Missing composite.");
        int changed = 0;
        for (int y = 0; y < 64; y++)
        for (int x = 0; x < 48; x++)
        {
            int sx = (id == 617 ? 0 : u) + x + x / 16 * 2;
            int sy = y + y / 16 * 2;
            var tile = sheet.Pixels.AsSpan((sy * sheet.Width + sx) * 4, 4);
            var expected = tile;
            if (id == 617 && y < 48)
                expected = extra.Pixels.AsSpan(((u / 54 * 50 + y) * extra.Width + x) * 4, 4);
            if (id == 597 && tile[3] == 0 && x >= 9 && x < 39 && y < 46)
            {
                var crystal = extra.Pixels.AsSpan((y * extra.Width + (u / 54 + 3) * 30 + x - 9) * 4, 4);
                if (crystal[3] != 0) expected = crystal;
            }
            if (!expected.SequenceEqual(tile)) changed++;
            if (!expected.SequenceEqual(pixels.AsSpan((y * 48 + x) * 4, 4)))
                throw new InvalidOperationException($"Incorrect composite for {id} at {x},{y}.");
        }
        if (changed == 0) throw new InvalidOperationException($"Missing extra layer for {id}.");
    }

    private static async Task VerifyExports(DocumentViewModel doc)
    {
        var directory = Directory.CreateTempSubdirectory("TEdit5-export-check-");
        try
        {
            int x = doc.World.TilesWide / 2, y = doc.World.TilesHigh / 2;
            doc.Selection.SetRectangle(new(x, y), new(x + 18, y + 11));
            if (doc.ExportSelection == null || doc.ExportMapTilesAction == null || doc.PanRequested == null)
                throw new InvalidOperationException("Missing viewport handlers.");
            doc.PanRequested(1, 0, false);
            doc.PanRequested(-1, 0, false);
            if (doc.GetMapView == null || doc.SetMapView == null || doc.CaptureMapRegionAsync == null)
                throw new InvalidOperationException("Missing map capture handlers.");
            doc.SetMapView(x, y, .125f);
            var precise = System.Text.Json.JsonSerializer.SerializeToElement(doc.GetMapView());
            if (precise.GetProperty("centerX").GetDouble() != x || precise.GetProperty("centerY").GetDouble() != y ||
                precise.GetProperty("zoom").GetDouble() != .125)
                throw new InvalidOperationException($"Map camera failed to round-trip: {precise}.");
            doc.SetMapView(x, y, 8);
            string camera = System.Text.Json.JsonSerializer.Serialize(doc.GetMapView());
            foreach (int scale in new[] { 1, 16 })
            {
                doc.Layers.ShowTextures = scale > 1;
                var bytes = await doc.CaptureMapRegionAsync(doc.Selection.SelectionArea, scale, default);
                using var capture = SkiaSharp.SKBitmap.Decode(bytes ?? throw new InvalidOperationException("Capture failed."));
                if (capture.Width != 19 * scale || capture.Height != 12 * scale ||
                    camera != System.Text.Json.JsonSerializer.Serialize(doc.GetMapView()))
                    throw new InvalidOperationException("Unexpected camera or capture dimensions.");
                if (scale == 1 && capture.Pixels.Any(pixel => pixel.Alpha != 255))
                    throw new InvalidOperationException("Map capture did not composite translucent pixels.");
            }
            Console.WriteLine("Pixel and textured map region capture passed.");
            // The center of the world can be solid. Exercise an actual translucent map pixel when available.
            await CheckLiquidCapture(doc);
            var chest = doc.World.Chests.FirstOrDefault(c => doc.World.ValidTileLocation(c.X + 1, c.Y + 1)
                && doc.World.ValidTileLocation(c.X, c.Y) && doc.World.Tiles[c.X, c.Y].IsActive
                && doc.World.Tiles[c.X, c.Y].Type == 21);
            if (chest != null && AppTextures.IsAvailable)
            {
                var area = new TEdit.Geometry.RectangleInt32(chest.X, chest.Y, 2, 2);
                var previous = doc.Inspection.SelectedObject;
                try
                {
                    doc.Inspection.SelectedObject = null;
                    var closed = await doc.CaptureMapRegionAsync(area, 16, default);
                    doc.Inspection.OpenObject(chest);
                    var open = await doc.CaptureMapRegionAsync(area, 16, default);
                    doc.Inspection.SelectedObject = null;
                    var reset = await doc.CaptureMapRegionAsync(area, 16, default);
                    if (closed == null || open == null || closed.AsSpan().SequenceEqual(open) ||
                        !closed.AsSpan().SequenceEqual(reset))
                        throw new InvalidOperationException("Chest frame did not follow selection.");
                    Console.WriteLine("Chest open and close frames passed.");
                }
                finally { doc.Inspection.SelectedObject = previous; }
            }
            foreach (int scale in new[] { 1, 4, 8, 16 })
            {
                var file = Path.Combine(directory.FullName, $"{scale}.png");
                await doc.ExportSelection(file, scale, null);
                using var image = SkiaSharp.SKBitmap.Decode(file);
                if (image.Width != 19 * scale || image.Height != 12 * scale)
                    throw new InvalidOperationException("Unexpected exported selection size.");
                if (scale != 1) continue;
                var background = DesktopGlWorldRenderBox.ClearColor;
                for (int row = 0; row < image.Height; row++)
                for (int col = 0; col < image.Width; col++)
                {
                    var color = TEdit.Render.PixelMap.GetTileColor(doc.World.Tiles[x + col, y + row], background);
                    if (color.A < 255) color = TEdit.Render.PixelMap.AlphaBlend(background, color);
                    if (image.GetPixel(col, row) != new SkiaSharp.SKColor(color.R, color.G, color.B, color.A))
                        throw new InvalidOperationException($"WPF map color mismatch at {col},{row}.");
                }
            }
            if (!await doc.ExportMapTilesAction(directory.FullName, doc.Selection.SelectionArea, null))
                throw new InvalidOperationException("Map export failed.");
            foreach (var (level, scale) in TEdit.Export.LeafletTileExporter.TexturedZoomLevels)
            {
                using var full = SkiaSharp.SKBitmap.Decode(Path.Combine(directory.FullName, $"{scale}.png"));
                for (int start = 0; start < full.Width; start += 256)
                {
                    using var tile = SkiaSharp.SKBitmap.Decode(Path.Combine(directory.FullName, "tiles",
                        level.ToString(), $"{start / 256}_0.png"));
                    if (tile.Width != 256 || tile.Height != 256) throw new InvalidOperationException("Invalid tile size.");
                    for (int row = 0; row < tile.Height; row++)
                    for (int col = 0; col < tile.Width; col++)
                    {
                        var actual = tile.GetPixel(col, row);
                        if (start + col < full.Width && row < full.Height
                            ? actual != full.GetPixel(start + col, row) : actual.Alpha != 0)
                            throw new InvalidOperationException($"Leaflet tile mismatch at {level}/{start + col},{row}.");
                    }
                }
            }
            Console.WriteLine("PNG 1/4/8/16x and six-level Leaflet export checks passed.");
        }
        finally { directory.Delete(recursive: true); }
    }

    private static async Task CheckLiquidCapture(DocumentViewModel doc)
    {
        var world = doc.World;
        for (int x = 0; x < world.TilesWide; x++)
        for (int y = 0; y < world.TilesHigh; y++)
        {
            var tile = world.Tiles[x, y];
            if (tile.LiquidAmount == 0 || tile.IsActive) continue;
            var color = WorldPixelChunks.TileColor(tile, WorldPixelChunks.Background(world, y), doc.Layers);
            if (color.A is 0 or 255) continue;
            var png = await doc.CaptureMapRegionAsync!(new TEdit.Geometry.RectangleInt32(x, y, 1, 1), 1, default);
            using var capture = SkiaSharp.SKBitmap.Decode(png ?? throw new InvalidOperationException("Liquid capture failed."));
            if (capture.GetPixel(0, 0).Alpha != 255)
                throw new InvalidOperationException("Liquid capture left the background translucent.");
            Console.WriteLine($"Liquid capture composited source alpha {color.A} over the map background.");
            return;
        }
    }

    private static async Task VerifyCatalog(DesktopGlWorldRenderBox view, DocumentViewModel doc)
    {
        var root = Directory.CreateTempSubdirectory("TEdit5-catalog-");
        var original = doc.World.TwldData;
        const ushort virtualId = 60000;
        try
        {
            var images = root.CreateSubdirectory("Images");
            var mods = root.CreateSubdirectory("Mods");
            doc.Layers.ShowTextures = false;
            doc.World.TwldData = new()
            {
                VirtualTileIdToMapIndex = { [virtualId] = 0 },
                VirtualWallIdToMapIndex = { [virtualId] = 0 },
                TileMap = { new() { ModName = "Test", Name = "Coral" } },
                WallMap = { new() { ModName = "Test", Name = "SafeStone" } }
            };
            AppTextures.Start(root.FullName, Path.Combine(root.FullName, "Cache"), [mods.FullName]);
            await Task.WhenAll(AppTextures.Ready, AppTextures.ModsReady);
            async Task CheckFrame(Func<Task> change, Action<WorldTextures> verify)
            {
                int generation = AppTextures.Generation;
                var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                void Check(bool textured, int count, GlInterface gl, Avalonia.PixelSize size, WorldTextures textures)
                {
                    if (AppTextures.Generation == generation || done.Task.IsCompleted) return;
                    try { verify(textures); done.TrySetResult(); }
                    catch (Exception ex) { done.TrySetException(ex); }
                }
                view.FrameDrawn += Check;
                try
                {
                    await change();
                    await done.Task.WaitAsync(TimeSpan.FromSeconds(15));
                }
                finally { view.FrameDrawn -= Check; }
            }

            Texture2D? sample = null;
            await CheckFrame(() => { AppTextures.Refresh(); return Task.CompletedTask; }, textures =>
            {
                sample = textures.GetTile(0);
                if (sample.Width != 288 || textures.GetTile(virtualId) != textures.DefaultTexture ||
                    textures.GetWall(virtualId) != textures.DefaultTexture)
                    throw new InvalidOperationException("Expected bundled dirt and no mod stand-ins.");
            });
            File.WriteAllBytes(Path.Combine(images.FullName, "Tiles_0.xnb"), TestXnb());
            await CheckFrame(AppTextures.RefreshAsync, textures =>
            {
                if (!sample!.IsDisposed || textures.GetTile(0).Width != 3 ||
                    textures.GetWall(1) == textures.DefaultTexture || textures.GetTile(virtualId) != textures.DefaultTexture)
                    throw new InvalidOperationException("Installed override or per-key fallback failed.");
            });

            using (var writer = new BinaryWriter(File.Create(Path.Combine(mods.FullName, "Test.tmod"))))
            {
                writer.Write("TMOD"u8);
                writer.Write("2026.6");
                writer.Write(new byte[276]);
                writer.Write(0);
                writer.Write("Test");
                writer.Write("1.0");
                writer.Write(2);
                foreach (string name in new[] { "Tiles/CoralTile", "Walls/Stone" })
                {
                    writer.Write(name + ".rawimg");
                    writer.Write(16);
                    writer.Write(16);
                }
                foreach (byte red in new byte[] { 17, 29 })
                {
                    writer.Write(1);
                    writer.Write(1);
                    writer.Write(1);
                    writer.Write(new byte[] { red, 1, 2, 255 });
                }
            }
            await CheckFrame(AppTextures.RefreshModsAsync, textures =>
            {
                var pixel = new Color[1];
                textures.GetTile(virtualId).GetData(pixel);
                if (pixel[0].R != 17) throw new InvalidOperationException("Virtual tile upload failed.");
                textures.GetWall(virtualId).GetData(pixel);
                if (pixel[0].R != 29) throw new InvalidOperationException("Virtual wall upload failed.");
            });
            Console.WriteLine("Bundled fallback, installed override, idle redraw and virtual mod tile/wall GPU checks passed.");
        }
        finally
        {
            doc.World.TwldData = original;
            AppTextures.Shutdown();
            root.Delete(recursive: true);
        }
    }

    private static int[] ReadFrame(GlInterface gl, Avalonia.PixelSize size)
    {
        var pixels = new int[size.Width * size.Height];
        var pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try { gl.ReadPixels(0, 0, size.Width, size.Height, 0x1908, 0x1401, pin.AddrOfPinnedObject()); }
        finally { pin.Free(); }
        if (pixels.AsSpan().IndexOfAnyExcept(pixels[0]) < 0)
            throw new InvalidOperationException("Empty stationary frame.");
        return pixels;
    }

    public static void Run(Scene scene)
    {
        if (DesktopGlSurface.FramebufferSize(new Avalonia.Size(1085, 603), 1.25) != new Avalonia.PixelSize(1356, 753)
            || DesktopGlSurface.FramebufferSize(default, 1.5) != new Avalonia.PixelSize(1, 1))
            throw new InvalidOperationException("Framebuffer sizing drifted from Avalonia.");
        CheckTextureReader();
        var start = scene.Start;
        if (start.ZoomAt(50, 90, true).ZoomAt(50, 90, false) != start)
            throw new InvalidOperationException("Zoom drifted.");
        Console.WriteLine("XNB header, color key and camera checks passed.");
    }

    // Exercise the pinned XNB entry point without preloading a game installation.
    private static byte[] TestXnb()
    {
        using var input = new MemoryStream();
        using var writer = new BinaryWriter(input);
        writer.Write("XNBw"u8);
        writer.Write((byte)5);
        writer.Write((byte)0);
        writer.Write(0);
        writer.Write7BitEncodedInt(1);
        writer.Write("Microsoft.Xna.Framework.Content.Texture2DReader, Microsoft.Xna.Framework.Graphics");
        writer.Write(0);
        writer.Write7BitEncodedInt(0);
        writer.Write7BitEncodedInt(1);
        writer.Write((int)SurfaceFormat.Color);
        writer.Write(3);
        writer.Write(1);
        writer.Write(1);
        writer.Write(12);
        writer.Write(Color.Magenta.PackedValue);
        writer.Write(new Color(247, 119, 249).PackedValue);
        writer.Write(Color.White.PackedValue);
        input.Position = 6;
        writer.Write((int)input.Length);
        return input.ToArray();
    }

    private static void CheckTextureReader()
    {
        using var input = new MemoryStream(TestXnb());
        using var manager = new ContentManager(new GameServiceContainer());
        using var reader = TextureReader.Open(manager, input);
        if (!TextureReader.ReadHeader(reader, out var width, out var height, out var size)
            || width != 3 || height != 1 || size != 12) throw new InvalidDataException("XNB header mismatch.");
        Span<byte> colors = stackalloc byte[12];
        TextureReader.ReadPixels(reader, colors);
        if (BitConverter.ToUInt64(colors) != 0 || BitConverter.ToUInt32(colors[8..]) != uint.MaxValue)
            throw new InvalidDataException("XNB color key mismatch.");
    }
}
