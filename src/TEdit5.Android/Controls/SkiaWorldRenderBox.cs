using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Threading;
using SkiaSharp;
using TEdit.Common;
using TEdit.Editor;
using TEdit.Editor.Tools;
using TEdit.Editor.Undo;
using TEdit.Export;
using TEdit.Geometry;
using TEdit.Properties;
using TEdit.Render;
using TEdit.Terraria;
using TEdit.ViewModel;
using TEdit5.Controls.WorldRenderEngine;
using TEdit5.Editor;
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Inspect;
using TEdit5.ViewModels.Tools;
using XnaColor = Microsoft.Xna.Framework.Color;

namespace TEdit5.Android.Controls;

/// <summary>
/// Pure SkiaSharp chunked world viewport for Android that plugs directly into TEdit5's
/// upstream DocumentViewModel, IMouseTool pipeline, LayerSettings, Selection, and UndoManager.
/// Supports pinch-to-zoom, two-finger pan, single-finger pan (Arrow tool) or edit (active tool),
/// and mouse wheel/right-drag for emulators and keyboards/mice.
/// </summary>
public sealed class SkiaWorldRenderBox : Control
{
    private const int ChunkSize = 128;
    private const int MaxCachedChunks = 160;
    private const double MinZoom = 0.08;
    private const double MaxZoom = 48.0;

    private readonly object _cacheGate = new();
    private readonly object _frameGate = new();
    private DocumentViewModel? _document;
    private readonly Dictionary<(int Cx, int Cy), (SKImage Image, long Stamp)> _chunks = new();
    private long _chunkStamp;
    private readonly SkiaTextureAtlas _textureAtlas = new();
    private readonly BuffTileCache _buffCache = new();
    private bool _buffsLoaded;
    private SKImage? _overviewImage;
    private bool _overviewDirty = true;
    private PixelMap.Palette? _cachedPalette;
    private int _layerSignature = -1;
    private ViewportMask _cachedMask;
    private bool _nextFrameScheduled;

    // Retained offscreen frame surface so UI overlays/menus/popups over the viewport don't redraw the world.
    private SKSurface? _frameSurface;
    private GRContext? _frameGrContext;
    private PixelSize _frameSize;
    private volatile bool _frameDirty = true;
    private Point _lastRenderedOrigin = new(double.NaN, double.NaN);
    private double _lastRenderedZoom = double.NaN;
    private WeakReference<DocumentViewModel>? _lastRenderedDoc;

    // Mobile touch action bar integration
    private bool _forcePanMode;
    private KeyModifiers _touchModifiers;
    private Vector2Int32? _strokeLineStart;
    private Vector2Int32? _strokeLineEnd;
    private int? _strokeLineDir;

    public static SkiaWorldRenderBox? ActiveViewport { get; private set; }
    public static event Action<SkiaWorldRenderBox?>? ActiveViewportChanged;
    public event Action? PickerSampled;

    public bool ForcePanMode
    {
        get => _forcePanMode;
        set
        {
            if (_forcePanMode == value) return;
            _forcePanMode = value;
            CancelGesture();
            RequestRedraw();
        }
    }

    public KeyModifiers TouchModifiers
    {
        get => _touchModifiers;
        set
        {
            if (_touchModifiers == value) return;
            _touchModifiers = value;
            RequestRedraw();
        }
    }

    public void RequestRedraw()
    {
        _frameDirty = true;
        InvalidateVisual();
    }

    private Point _center;
    private double? _mapZoom;
    private Point? _pendingOrigin;
    private string? _cameraPath;

    // Multi-touch & pointer gesture state
    private readonly Dictionary<int, Point> _activePointers = new();
    private bool _isPinching;
    private bool _suppressSingleUntilRelease;
    private Point _lastPinchMid;
    private double _lastPinchDist;

    private bool _isPanning;
    private Point _lastPanPoint;
    private Point _arrowDownScreen;
    private bool _arrowMoved;

    private IMouseTool? _pressedTool;
    private PointerPoint? _lastPointer;
    private PasteViewModel? _paste;
    private PasteDrag? _pasteDrag;
    private SelectionDrag? _selectionDrag;
    private PendingSelectPress? _pendingSelectPress;

    private sealed record SelectionDrag(
        SelectionHistoryState Before,
        int Left, int Top, int Right, int Bottom,
        int EdgeX, int EdgeY);

    private sealed record PendingSelectPress(
        SelectTool Tool,
        PointerPoint Point,
        Point ScreenPos,
        Point WorldPos,
        KeyModifiers Modifiers);

    private double Zoom => _mapZoom ?? (_document?.Zoom ?? 100) / 100.0;
    private Point Origin => new(_center.X - Bounds.Width / (2.0 * Zoom), _center.Y - Bounds.Height / (2.0 * Zoom));

    public SkiaWorldRenderBox()
    {
        ClipToBounds = true;
        Focusable = true;
        SizeChanged += (_, _) =>
        {
            _frameDirty = true;
            RestoreOrigin();
        };
        AttachedToVisualTree += (_, _) =>
        {
            ActiveViewport = this;
            ActiveViewportChanged?.Invoke(this);
            BindDocument(DataContext as DocumentViewModel);
        };
        DetachedFromVisualTree += (_, _) =>
        {
            if (ReferenceEquals(ActiveViewport, this))
            {
                ActiveViewport = null;
                ActiveViewportChanged?.Invoke(null);
            }
            BindDocument(null);
            ClearChunks();
            ReleaseFrameSurface();
            lock (_cacheGate) _textureAtlas.Dispose();
        };
        DataContextChanged += (_, _) =>
        {
            if (VisualRoot != null) BindDocument(DataContext as DocumentViewModel);
        };
    }

    private void BindDocument(DocumentViewModel? doc)
    {
        if (ReferenceEquals(_document, doc)) return;
        CancelGesture();

        if (_document is { } old)
        {
            old.SaveCamera = null;
            old.Saved -= SaveCamera;
            SaveCamera();
            ObservePaste(null);
            AppTextures.Changed -= InvalidatePaletteAndRedraw;
            WorldPalettes.Changed -= InvalidatePaletteAndRedraw;
            old.ExportSelection = null;
            old.PanRequested = null;
            old.SetFocusHandler(null);
            old.SetZoomHandler(null);
            old.TilesChanged -= OnTilesChanged;
            old.PropertyChanged -= OnDocChanged;
            old.World.PropertyChanged -= OnWorldOrLayerChanged;
            old.Layers.PropertyChanged -= OnWorldOrLayerChanged;
            old.Selection.PropertyChanged -= OnOverlayChanged;
            old.Inspection.PropertyChanged -= OnInspectionChanged;
            old.ToolSelection.PropertyChanged -= OnOverlayChanged;
            old.ToolSelection.Brush.PropertyChanged -= OnOverlayChanged;
        }

        ClearChunks();
        lock (_cacheGate) _textureAtlas.ResetWorldCache();
        _buffCache.Clear();
        _buffsLoaded = false;
        _document = doc;
        _cameraPath = doc?.FilePath;
        _pendingOrigin = null;
        _mapZoom = null;

        if (doc == null)
        {
            RequestRedraw();
            return;
        }

        AppTextures.Changed += InvalidatePaletteAndRedraw;
        WorldPalettes.Changed += InvalidatePaletteAndRedraw;
        ObservePaste(doc.Paste);
        doc.ExportSelection = ExportSelectionAsync;
        doc.PanRequested = PanByTiles;
        doc.SaveCamera = SaveCamera;
        doc.Saved += SaveCamera;
        doc.TilesChanged += OnTilesChanged;
        doc.PropertyChanged += OnDocChanged;
        doc.World.PropertyChanged += OnWorldOrLayerChanged;
        doc.Layers.PropertyChanged += OnWorldOrLayerChanged;
        doc.Selection.PropertyChanged += OnOverlayChanged;
        doc.Inspection.PropertyChanged += OnInspectionChanged;
        doc.ToolSelection.PropertyChanged += OnOverlayChanged;
        doc.ToolSelection.Brush.PropertyChanged += OnOverlayChanged;

        doc.SetFocusHandler(CenterAt);
        doc.SetZoomHandler((direction, _) => ZoomAt(direction > 0 ? 1.25 : 0.8, null));

        if (doc.WorldViews.GetState(_cameraPath) is { Zoom: > 0 } state &&
            float.IsFinite(state.Zoom) && float.IsFinite(state.ScrollX) && float.IsFinite(state.ScrollY))
        {
            SetCameraZoom(doc, state.Zoom);
            _pendingOrigin = new Point(-state.ScrollX, -state.ScrollY);
            RestoreOrigin();
        }
        else
        {
            FitWorld(doc);
        }
    }

    private void FitWorld(DocumentViewModel doc)
    {
        _center = new Point(doc.World.TilesWide / 2.0, doc.World.TilesHigh / 2.0);
        if (Bounds.Width > 10 && Bounds.Height > 10)
        {
            double z = Math.Min(Bounds.Width * 0.96 / doc.World.TilesWide, Bounds.Height * 0.96 / doc.World.TilesHigh);
            SetCameraZoom(doc, Math.Clamp(z, MinZoom, MaxZoom));
        }
        else
        {
            SetCameraZoom(doc, 0.35);
            _pendingOrigin = new Point(0, 0);
        }
        RequestRedraw();
    }

    private void RestoreOrigin()
    {
        if (_document is not { } doc || Bounds.Width <= 0 || Bounds.Height <= 0) return;
        if (_pendingOrigin is not { } origin) return;
        _pendingOrigin = null;
        if (origin == new Point(0, 0) && Math.Abs(Zoom - 0.35) < 0.001)
        {
            FitWorld(doc);
            return;
        }
        double width = Bounds.Width / Zoom;
        double height = Bounds.Height / Zoom;
        _center = new Point(
            Math.Clamp(origin.X, Math.Min(0, 1 - width), doc.World.TilesWide - 1) + width / 2,
            Math.Clamp(origin.Y, Math.Min(0, 1 - height), doc.World.TilesHigh - 1) + height / 2);
        RequestRedraw();
    }

    private void SaveCamera()
    {
        if (_document is not { } doc) return;
        var previous = _cameraPath;
        _cameraPath = doc.FilePath;
        if (_pendingOrigin != null || Bounds.Width <= 0 || Bounds.Height <= 0) return;
        var origin = Origin;
        if (previous != _cameraPath)
            doc.WorldViews.SaveState(previous, (float)-origin.X, (float)-origin.Y, (float)Zoom);
        doc.WorldViews.SaveState(_cameraPath, (float)-origin.X, (float)-origin.Y, (float)Zoom);
        doc.WorldViews.Flush();
    }

    private void SetCameraZoom(DocumentViewModel doc, double zoom)
    {
        double clamped = Math.Clamp(zoom, MinZoom, MaxZoom);
        _mapZoom = clamped;
        doc.Zoom = (int)Math.Round(clamped * 100);
    }

    private void CenterAt(int x, int y)
    {
        if (_document is not { } doc) return;
        _center = new Point(
            Math.Clamp(x, 0, Math.Max(0, doc.World.TilesWide - 1)),
            Math.Clamp(y, 0, Math.Max(0, doc.World.TilesHigh - 1)));
        double scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
        double minFocusZoom = Math.Max(2.5, (doc.Layers.TextureVisibilityZoomLevel + 0.5) / Math.Max(1.0, scale));
        if (Zoom < minFocusZoom) SetCameraZoom(doc, minFocusZoom);
        RequestRedraw();
    }

    private void PanByTiles(int dx, int dy, bool fast)
    {
        if (_document == null) return;
        double step = (fast ? 64 : 16) / Math.Max(0.25, Zoom);
        _center = new Point(_center.X + dx * step, _center.Y + dy * step);
        ClampCamera();
        RequestRedraw();
    }

    private void ZoomAt(double factor, Point? anchorScreen)
    {
        if (_document is not { } doc || Bounds.Width <= 0 || Bounds.Height <= 0) return;
        var anchor = anchorScreen ?? new Point(Bounds.Width / 2.0, Bounds.Height / 2.0);
        var worldBefore = ScreenToWorld(anchor);
        double next = Math.Clamp(Zoom * factor, MinZoom, MaxZoom);
        if (Math.Abs(next - Zoom) < 0.0001) return;
        SetCameraZoom(doc, next);
        var newOriginX = worldBefore.X - anchor.X / Zoom;
        var newOriginY = worldBefore.Y - anchor.Y / Zoom;
        _center = new Point(newOriginX + Bounds.Width / (2.0 * Zoom), newOriginY + Bounds.Height / (2.0 * Zoom));
        ClampCamera();
        RequestRedraw();
    }

    private void ClampCamera()
    {
        if (_document is not { } doc) return;
        double padX = Math.Max(32, doc.World.TilesWide * 0.15);
        double padY = Math.Max(32, doc.World.TilesHigh * 0.15);
        _center = new Point(
            Math.Clamp(_center.X, -padX, doc.World.TilesWide + padX),
            Math.Clamp(_center.Y, -padY, doc.World.TilesHigh + padY));
    }

    private Point ScreenToWorld(Point screen)
    {
        var origin = Origin;
        return new Point(origin.X + screen.X / Zoom, origin.Y + screen.Y / Zoom);
    }

    private void OnTilesChanged(int x, int y, int height, int width)
    {
        int w = Math.Max(1, width);
        int h = Math.Max(1, height);
        if (_document is { } doc && _buffsLoaded)
        {
            var world = doc.World;
            int x0 = Math.Max(0, x - 1);
            int y0 = Math.Max(0, y - 1);
            int x1 = Math.Min(world.TilesWide - 1, x + w);
            int y1 = Math.Min(world.TilesHigh - 1, y + h);
            for (int ty = y0; ty <= y1; ty++)
            for (int tx = x0; tx <= x1; tx++)
                _buffCache.UpdateTile(tx, ty, world.Tiles[tx, ty]);
        }
        Dispatcher.UIThread.Post(() =>
        {
            lock (_cacheGate)
            {
                _textureAtlas.InvalidateUvRange(x, y, w, h);
                InvalidateChunkRange(x, y, w, h);
                _overviewDirty = true;
            }
            RequestRedraw();
        }, DispatcherPriority.Render);
    }

    private void ObservePaste(PasteViewModel? paste)
    {
        _pasteDrag = null;
        if (_paste != null)
        {
            _paste.PropertyChanged -= OnPasteChanged;
            _paste.Options.PropertyChanged -= OnPasteChanged;
        }
        _paste = paste;
        if (_paste != null)
        {
            _paste.PropertyChanged += OnPasteChanged;
            _paste.Options.PropertyChanged += OnPasteChanged;
        }
    }

    private void RequestRedrawOnUi()
    {
        if (Dispatcher.UIThread.CheckAccess())
            RequestRedraw();
        else
            Dispatcher.UIThread.Post(RequestRedraw, DispatcherPriority.Render);
    }

    private void OnPasteChanged(object? sender, PropertyChangedEventArgs e) =>
        RequestRedrawOnUi();

    private void OnDocChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null or "" or nameof(DocumentViewModel.Paste))
            ObservePaste(_document?.Paste);
        if (e.PropertyName is nameof(DocumentViewModel.Zoom))
        {
            if (_document != null && Math.Abs(Zoom * 100 - _document.Zoom) > 1.5)
                _mapZoom = null;
        }
        RequestRedrawOnUi();
    }

    private void OnWorldOrLayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            ClearChunks();
            RequestRedraw();
        }
        else
        {
            Dispatcher.UIThread.Post(() =>
            {
                ClearChunks();
                RequestRedraw();
            }, DispatcherPriority.Render);
        }
    }

    private void OnOverlayChanged(object? sender, PropertyChangedEventArgs e) =>
        RequestRedrawOnUi();

    private void OnInspectionChanged(object? sender, PropertyChangedEventArgs e)
    {
        bool maskChanged = e.PropertyName is null or "" or nameof(InspectionState.Filter)
            or nameof(InspectionState.IsFilterEnabled) or nameof(InspectionState.Results);
        Dispatcher.UIThread.Post(() =>
        {
            if (maskChanged) ClearChunks();
            RequestRedraw();
        }, DispatcherPriority.Render);
    }

    private async Task ExportSelectionAsync(string filename, int scale, IProgress<ProgressChangedEventArgs>? progress)
    {
        if (_document is not { } doc || !doc.Selection.IsActive) return;
        var area = doc.Selection.SelectionArea;
        if (area.Width <= 0 || area.Height <= 0) return;

        var layers = doc.Layers;
        var clear = new XnaColor(32, 32, 32);

        if (scale <= 1)
        {
            await PngExporter.ExportPixelMapAsync(
                filename, area, doc.World, clear,
                layers.ShowWalls, layers.ShowTiles, layers.ShowLiquid,
                layers.ShowRedWires, layers.ShowBlueWires, layers.ShowGreenWires, layers.ShowYellowWires,
                progress);
            return;
        }

        using var exportAtlas = new SkiaTextureAtlas();
        var exportLock = new object();
        var palette = WorldPalettes.Get(layers.ColorMode);

        await PngExporter.ExportTexturedAsync(
            filename, area, scale, clear,
            (worldX, worldY, pixelW, pixelH, s) =>
            {
                doc.ExportCancellation.ThrowIfCancellationRequested();
                using var bitmap = new SKBitmap(pixelW, pixelH, SKColorType.Rgba8888, SKAlphaType.Premul);
                using var canvas = new SKCanvas(bitmap);
                canvas.Clear(new SKColor(32, 32, 32, 255));

                if (AppTextures.IsAvailable && layers.ShowTextures)
                {
                    lock (exportLock)
                    {
                        exportAtlas.DrawTexturedView(
                            canvas, doc.World, layers, null,
                            worldX, worldY, s, pixelW, pixelH,
                            worldX, worldY,
                            Math.Min(doc.World.TilesWide, worldX + (pixelW + s - 1) / s),
                            Math.Min(doc.World.TilesHigh, worldY + (pixelH + s - 1) / s));
                    }
                }
                else
                {
                    int tilesW = Math.Min(doc.World.TilesWide - worldX, (pixelW + s - 1) / s);
                    int tilesH = Math.Min(doc.World.TilesHigh - worldY, (pixelH + s - 1) / s);
                    using var p = new SKPaint { Style = SKPaintStyle.Fill };
                    for (int ty = 0; ty < tilesH; ty++)
                    {
                        var bg = layers.ShowBackgrounds ? WorldPixelChunks.Background(doc.World, worldY + ty) : TEditColor.Black;
                        for (int tx = 0; tx < tilesW; tx++)
                        {
                            var c = WorldPixelChunks.TileColor(doc.World.Tiles[worldX + tx, worldY + ty], bg, layers, palette);
                            p.Color = new SKColor(c.R, c.G, c.B, 255);
                            canvas.DrawRect(tx * s, ty * s, s, s, p);
                        }
                    }
                }

                canvas.Flush();
                return MemoryMarshal.Cast<byte, XnaColor>(bitmap.GetPixelSpan()).ToArray();
            },
            progress);
    }

    private void InvalidatePaletteAndRedraw()
    {
        ClearChunks();
        RequestRedraw();
    }

    internal void ReleaseFrameSurface()
    {
        lock (_frameGate)
        {
            _frameSurface?.Dispose();
            _frameSurface = null;
            _frameGrContext = null;
            _frameSize = default;
            _frameDirty = true;
            _lastRenderedDoc = null;
        }
    }

    private void InvalidateChunkRange(int x, int y, int width, int height)
    {
        lock (_cacheGate)
        {
            if (_document == null || _chunks.Count == 0) return;
            var world = _document.World;
            int cx0 = Math.Max(0, x / ChunkSize);
            int cy0 = Math.Max(0, y / ChunkSize);
            int cx1 = Math.Min((world.TilesWide - 1) / ChunkSize, (x + width - 1) / ChunkSize);
            int cy1 = Math.Min((world.TilesHigh - 1) / ChunkSize, (y + height - 1) / ChunkSize);
            for (int cy = cy0; cy <= cy1; cy++)
            for (int cx = cx0; cx <= cx1; cx++)
            {
                if (_chunks.Remove((cx, cy), out var entry))
                    entry.Image.Dispose();
            }
        }
    }

    private void ClearChunks()
    {
        lock (_cacheGate)
        {
            foreach (var entry in _chunks.Values) entry.Image.Dispose();
            _chunks.Clear();
            _overviewImage?.Dispose();
            _overviewImage = null;
            _overviewDirty = true;
        }
    }

    private void EvictChunksIfNeeded(int cx0, int cy0, int cx1, int cy1)
    {
        lock (_cacheGate)
        {
            if (_chunks.Count <= MaxCachedChunks) return;

            int target = MaxCachedChunks * 3 / 4;
            var candidates = new List<((int Cx, int Cy) Key, long Stamp)>(_chunks.Count);
            foreach (var kv in _chunks)
            {
                var (cx, cy) = kv.Key;
                if (cx >= cx0 && cx <= cx1 && cy >= cy0 && cy <= cy1) continue;
                candidates.Add((kv.Key, kv.Value.Stamp));
            }
            if (candidates.Count == 0) return;

            candidates.Sort((a, b) => a.Stamp.CompareTo(b.Stamp));
            int count = Math.Min(Math.Max(1, _chunks.Count - target), candidates.Count);
            for (int i = 0; i < count; i++)
            {
                if (_chunks.Remove(candidates[i].Key, out var evicted))
                    evicted.Image.Dispose();
            }
        }
    }

    private SKImage EnsureOverview(DocumentViewModel doc, PixelMap.Palette? palette, ViewportMask mask)
    {
        if (_overviewImage != null && !_overviewDirty)
            return _overviewImage;

        _overviewImage?.Dispose();
        var world = doc.World;
        var layers = doc.Layers;
        int w = Math.Clamp(world.TilesWide, 1, 640);
        int h = Math.Clamp((int)Math.Round(w * (double)world.TilesHigh / Math.Max(1, world.TilesWide)), 1, 320);

        using var bitmap = new SKBitmap(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque);
        var pixels = MemoryMarshal.Cast<byte, SKColor>(bitmap.GetPixelSpan());

        for (int row = 0; row < h; row++)
        {
            int wy = row * world.TilesHigh / h;
            var bg = layers.ShowBackgrounds ? WorldPixelChunks.Background(world, wy) : TEditColor.Black;
            int rowOffset = row * w;
            for (int col = 0; col < w; col++)
            {
                int wx = col * world.TilesWide / w;
                var c = WorldPixelChunks.TileColor(world.Tiles[wx, wy], bg, layers, palette);
                c = ApplyMaskColor(world, wx, wy, c, bg, mask);
                pixels[rowOffset + col] = new SKColor(c.R, c.G, c.B, 255);
            }
        }

        bitmap.SetImmutable();
        _overviewImage = SKImage.FromBitmap(bitmap);
        _overviewDirty = false;
        return _overviewImage;
    }

    private void ScheduleMoreChunks()
    {
        if (_nextFrameScheduled) return;
        _nextFrameScheduled = true;
        Dispatcher.UIThread.Post(() =>
        {
            _nextFrameScheduled = false;
            RequestRedraw();
        }, DispatcherPriority.Background);
    }

    private static int ComputeLayerSignature(LayerSettings layers)
    {
        int s = 0;
        if (layers.ShowTiles) s |= 1 << 0;
        if (layers.ShowWalls) s |= 1 << 1;
        if (layers.ShowLiquid) s |= 1 << 2;
        if (layers.ShowRedWires) s |= 1 << 3;
        if (layers.ShowBlueWires) s |= 1 << 4;
        if (layers.ShowGreenWires) s |= 1 << 5;
        if (layers.ShowYellowWires) s |= 1 << 6;
        if (layers.ShowCoatings) s |= 1 << 7;
        if (layers.ShowBackgrounds) s |= 1 << 8;
        s |= ((int)layers.ColorMode) << 10;
        return s;
    }

    private SKImage GetOrBuildChunk(DocumentViewModel doc, int cx, int cy, PixelMap.Palette? palette, ViewportMask mask)
    {
        lock (_cacheGate)
        {
            return GetOrBuildChunkCore(doc, cx, cy, palette, mask);
        }
    }

    private SKImage GetOrBuildChunkCore(DocumentViewModel doc, int cx, int cy, PixelMap.Palette? palette, ViewportMask mask)
    {
        long stamp = ++_chunkStamp;
        if (_chunks.TryGetValue((cx, cy), out var existing))
        {
            _chunks[(cx, cy)] = (existing.Image, stamp);
            return existing.Image;
        }

        var world = doc.World;
        var layers = doc.Layers;
        int startX = cx * ChunkSize;
        int startY = cy * ChunkSize;
        int w = Math.Min(ChunkSize, world.TilesWide - startX);
        int h = Math.Min(ChunkSize, world.TilesHigh - startY);

        using var bitmap = new SKBitmap(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque);
        var pixels = MemoryMarshal.Cast<byte, SKColor>(bitmap.GetPixelSpan());

        for (int row = 0; row < h; row++)
        {
            int wy = startY + row;
            var bg = layers.ShowBackgrounds ? WorldPixelChunks.Background(world, wy) : TEditColor.Black;
            int rowOffset = row * w;
            for (int col = 0; col < w; col++)
            {
                int wx = startX + col;
                var c = WorldPixelChunks.TileColor(world.Tiles[wx, wy], bg, layers, palette);
                c = ApplyMaskColor(world, wx, wy, c, bg, mask);
                pixels[rowOffset + col] = new SKColor(c.R, c.G, c.B, 255);
            }
        }

        bitmap.SetImmutable();
        var image = SKImage.FromBitmap(bitmap);
        _chunks[(cx, cy)] = (image, stamp);
        return image;
    }

    private static XnaColor ApplyMaskColor(World world, int x, int y, XnaColor pixel, TEditColor bg, ViewportMask mask)
    {
        if ((mask.Filter == null && mask.Find == null) || !mask.IsMasked(world, x, y))
            return pixel;

        if (mask.Filter is { Hide: true } filter)
        {
            uint argb = filter.BackgroundArgb;
            return filter.Background switch
            {
                FilterBackground.Transparent => new XnaColor(32, 32, 32),
                FilterBackground.Custom => new XnaColor((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb),
                _ => new XnaColor(bg.R, bg.G, bg.B)
            };
        }

        int lum = (int)(pixel.R * .299 + pixel.G * .587 + pixel.B * .114);
        var gray = XnaColor.Lerp(pixel, new XnaColor(lum, lum, lum), mask.Desaturate);
        return XnaColor.Lerp(gray, XnaColor.Black, mask.Darken);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (_document == null) return;
        ZoomAt(e.Delta.Y > 0 ? 1.25 : 0.8, e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_document is not { } doc) return;

        var pos = e.GetPosition(this);
        var pt = e.GetCurrentPoint(this);
        _lastPointer = pt;
        _activePointers[e.Pointer.Id] = pos;
        e.Pointer.Capture(this);

        // Two or more fingers -> pinch-to-zoom + two-finger pan regardless of active tool
        if (_activePointers.Count >= 2)
        {
            CancelGesture();
            _isPinching = true;
            _suppressSingleUntilRelease = true;
            UpdatePinchState(out _lastPinchMid, out _lastPinchDist);
            e.Handled = true;
            return;
        }

        // Right or middle mouse button pans (emulator / external mouse)
        if (pt.Properties.IsRightButtonPressed || pt.Properties.IsMiddleButtonPressed)
        {
            _isPanning = true;
            _lastPanPoint = pos;
            e.Handled = true;
            return;
        }

        if (_suppressSingleUntilRelease)
        {
            e.Handled = true;
            return;
        }

        var worldPos = ScreenToWorld(pos);
        UpdateCursor(doc, worldPos);

        // If a schematic paste preview is active, single-finger tap/drag positions, resizes, or stamps it.
        if (doc.Paste is { } paste)
        {
            if (doc.InstantPaste)
            {
                int ix = (int)Math.Floor(worldPos.X);
                int iy = (int)Math.Floor(worldPos.Y);
                if (doc.World.ValidTileLocation(ix, iy) && doc.Operation == null)
                {
                    paste.X = ix;
                    paste.Y = iy;
                    _ = paste.StampAsync();
                }
                e.Handled = true;
                return;
            }

            double scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
            var edge = PasteDrag.HitTest(paste, pos, Origin, Zoom, scale);
            int tx = (int)Math.Floor(worldPos.X);
            int ty = (int)Math.Floor(worldPos.Y);
            if (edge == default && (tx < paste.X || tx >= paste.X + paste.Width || ty < paste.Y || ty >= paste.Y + paste.Height))
            {
                paste.X = Math.Clamp(tx, 0, paste.MaxX);
                paste.Y = Math.Clamp(ty, 0, paste.MaxY);
            }
            _pasteDrag = new PasteDrag(paste.X, paste.Y, paste.Width, paste.Height, tx, ty, edge.X, edge.Y);
            RequestRedraw();
            e.Handled = true;
            return;
        }

        // Mobile UX: when Arrow tool is selected OR ForcePanMode is enabled from the touch bar,
        // single-finger drag pans smoothly, while a tap (in Arrow mode) inspects chest/sign/special tile!
        var activeTool = doc.ToolSelection.ActiveTool;
        if (_forcePanMode || activeTool is ArrowTool or null)
        {
            _isPanning = true;
            _lastPanPoint = pos;
            _arrowDownScreen = pos;
            _arrowMoved = false;
            e.Handled = true;
            return;
        }

        // In Selection mode, dragging a corner/edge handle adjusts the existing selection bounds,
        // allowing users to pan/zoom freely between adjustments without multi-finger conflicts.
        if (activeTool is SelectTool && doc.Selection.IsActive &&
            doc.Selection.SelectionArea is { Width: > 0, Height: > 0 } selArea &&
            HitTestSelectionHandle(selArea, pos) is { } selEdge)
        {
            _selectionDrag = new SelectionDrag(
                SelectionHistoryState.Capture(doc.Selection),
                selArea.Left, selArea.Top,
                selArea.Right - 1, selArea.Bottom - 1,
                selEdge.X, selEdge.Y);
            RequestRedraw();
            e.Handled = true;
            return;
        }

        // Delegate directly to upstream TEdit5 IMouseTool with merged touch/hardware modifiers!
        // For SelectTool, defer Press() until the finger moves past a small touch slop so the
        // first finger of a two-finger pan/zoom never destroys the existing selection.
        var mods = e.KeyModifiers | _touchModifiers;
        if (activeTool is SelectTool selectTool)
        {
            _pendingSelectPress = new PendingSelectPress(selectTool, pt, pos, ClampWorldPoint(doc, worldPos), mods);
            e.Handled = true;
            return;
        }

        _pressedTool = activeTool;
        var pressPos = worldPos;
        if (activeTool is StrokeTool && mods.HasFlag(KeyModifiers.Shift) && !doc.ToolSelection.IsRouting)
        {
            var clamped = ClampWorldPoint(doc, worldPos);
            _strokeLineStart = new Vector2Int32((int)clamped.X, (int)clamped.Y);
            _strokeLineEnd = _strokeLineStart;
            _strokeLineDir = null;
        }
        else
        {
            _strokeLineStart = null;
            _strokeLineEnd = null;
            _strokeLineDir = null;
        }
        _pressedTool.Press(doc.WorldEditor, pt, pressPos, mods);
        RequestRedraw();
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_document is not { } doc) return;

        var pos = e.GetPosition(this);
        var pt = e.GetCurrentPoint(this);
        _lastPointer = pt;
        bool tracked = _activePointers.ContainsKey(e.Pointer.Id);
        if (tracked) _activePointers[e.Pointer.Id] = pos;

        if (_isPinching && _activePointers.Count >= 2)
        {
            UpdatePinchState(out var mid, out var dist);
            var delta = mid - _lastPinchMid;
            _center = new Point(_center.X - delta.X / Zoom, _center.Y - delta.Y / Zoom);
            if (_lastPinchDist > 4 && dist > 4)
                ZoomAt(dist / _lastPinchDist, mid);
            else
            {
                ClampCamera();
                RequestRedraw();
            }
            _lastPinchMid = mid;
            _lastPinchDist = dist;
            e.Handled = true;
            return;
        }

        var worldPos = ScreenToWorld(pos);
        UpdateCursor(doc, worldPos);

        if (_pendingSelectPress is { } pending && tracked)
        {
            double dx = pos.X - pending.ScreenPos.X;
            double dy = pos.Y - pending.ScreenPos.Y;
            if (dx * dx + dy * dy >= 6.0 * 6.0)
            {
                _pendingSelectPress = null;
                _pressedTool = pending.Tool;
                pending.Tool.Press(doc.WorldEditor, pending.Point, pending.WorldPos, pending.Modifiers);
                pending.Tool.Move(doc.WorldEditor, pt, ClampWorldPoint(doc, worldPos), e.KeyModifiers | _touchModifiers);
                RequestRedraw();
            }
            e.Handled = true;
            return;
        }

        if (_selectionDrag is { } selDrag && tracked)
        {
            var clamped = ClampWorldPoint(doc, worldPos);
            int tx = (int)Math.Floor(clamped.X);
            int ty = (int)Math.Floor(clamped.Y);
            int x1 = selDrag.EdgeX == -1 ? tx : selDrag.Left;
            int y1 = selDrag.EdgeY == -1 ? ty : selDrag.Top;
            int x2 = selDrag.EdgeX == 1 ? tx : selDrag.Right;
            int y2 = selDrag.EdgeY == 1 ? ty : selDrag.Bottom;
            doc.Selection.SetRectangle(new Vector2Int32(x1, y1), new Vector2Int32(x2, y2));
            RequestRedraw();
            e.Handled = true;
            return;
        }

        if (doc.Paste is { } paste && _pasteDrag is { } drag && tracked)
        {
            drag.Move(paste, (int)Math.Floor(worldPos.X), (int)Math.Floor(worldPos.Y));
            RequestRedraw();
            e.Handled = true;
            return;
        }

        if (_isPanning && tracked)
        {
            var delta = pos - _lastPanPoint;
            if (Math.Abs(pos.X - _arrowDownScreen.X) > 6 || Math.Abs(pos.Y - _arrowDownScreen.Y) > 6)
                _arrowMoved = true;
            _lastPanPoint = pos;
            _center = new Point(_center.X - delta.X / Zoom, _center.Y - delta.Y / Zoom);
            ClampCamera();
            RequestRedraw();
            e.Handled = true;
            return;
        }

        if (_pressedTool != null && tracked)
        {
            var mods = e.KeyModifiers | _touchModifiers;
            var clamped = ClampWorldPoint(doc, worldPos);
            if (_strokeLineStart is { } start && mods.HasFlag(KeyModifiers.Shift))
            {
                var end = new Vector2Int32((int)clamped.X, (int)clamped.Y);
                if (mods.HasFlag(KeyModifiers.Control))
                {
                    int dx = Math.Abs(start.X - end.X), dy = Math.Abs(start.Y - end.Y);
                    if (dx > 1 || dy > 1) _strokeLineDir ??= ConstrainHelper.DetectDirection(dx, dy);
                    end = ConstrainHelper.Snap(end, start, _strokeLineDir ?? ConstrainHelper.Horizontal);
                }
                else
                {
                    _strokeLineDir = null;
                }
                _strokeLineEnd = end;
            }
            else
            {
                _strokeLineStart = null;
                _strokeLineEnd = null;
                _strokeLineDir = null;
            }
            _pressedTool.Move(doc.WorldEditor, pt, clamped, mods);
            RequestRedraw();
            e.Handled = true;
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        var pos = e.GetPosition(this);
        var pt = e.GetCurrentPoint(this);

        if (_document is { } doc && _isPanning && !_arrowMoved && !_forcePanMode && doc.ToolSelection.ActiveTool is ArrowTool &&
            !pt.Properties.IsRightButtonPressed && !pt.Properties.IsMiddleButtonPressed)
        {
            var wp = ScreenToWorld(pos);
            int tx = (int)Math.Floor(wp.X);
            int ty = (int)Math.Floor(wp.Y);
            if (doc.World.ValidTileLocation(tx, ty) && doc.Inspection.TrySelectAt(doc.World, tx, ty))
                doc.OpenPanel(SidebarTab.SpecialTiles);
        }

        ReleasePointer(e.Pointer, pt, pos, e.KeyModifiers | _touchModifiers);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        // Pass null pt so capture loss never synthesizes a tap at default(0,0).
        ReleasePointer(e.Pointer, null, default, _touchModifiers);
    }

    private void ReleasePointer(IPointer pointer, PointerPoint? pt, Point pos, KeyModifiers mods)
    {
        _activePointers.Remove(pointer.Id);
        if (_activePointers.Count < 2) _isPinching = false;

        if (_activePointers.Count == 0)
        {
            if (_pendingSelectPress is { } pending && _document is { } pendingDoc)
            {
                _pendingSelectPress = null;
                // Only treat a tap (<= 6dp) as a 1x1 selection when no selection is currently active;
                // when an active selection exists, ignore accidental taps so pinch/zoom stays safe.
                if (!pendingDoc.Selection.IsActive && pt.HasValue)
                {
                    pending.Tool.Press(pendingDoc.WorldEditor, pending.Point, pending.WorldPos, pending.Modifiers);
                    pending.Tool.Release(pendingDoc.WorldEditor, pt.Value, ClampWorldPoint(pendingDoc, ScreenToWorld(pending.ScreenPos)), mods);
                }
            }
            _isPanning = false;
            _pasteDrag = null;
            if (_selectionDrag is { } selDrag && _document is { } selDoc)
            {
                _selectionDrag = null;
                selDoc.UndoManager.RecordSelectionChange(selDoc.Selection, selDrag.Before, TimeSpan.Zero);
            }
            _strokeLineStart = null;
            _strokeLineEnd = null;
            _strokeLineDir = null;
            if (_pressedTool is { } tool && _document is { } doc)
            {
                _pressedTool = null;
                bool wasPicker = tool is PickerTool;
                if (pt.HasValue)
                    tool.Release(doc.WorldEditor, pt.Value, ClampWorldPoint(doc, ScreenToWorld(pos)), mods);
                else if (tool is DocumentTool dt)
                    dt.Finish();
                if (wasPicker)
                    PickerSampled?.Invoke();
            }
            _suppressSingleUntilRelease = false;
            RequestRedraw();
        }
    }

    private void CancelGesture()
    {
        _pendingSelectPress = null;
        _isPanning = false;
        _pasteDrag = null;
        if (_selectionDrag is { } selDrag && _document is { } selDoc)
        {
            _selectionDrag = null;
            selDoc.UndoManager.RecordSelectionChange(selDoc.Selection, selDrag.Before, TimeSpan.Zero);
        }
        _strokeLineStart = null;
        _strokeLineEnd = null;
        _strokeLineDir = null;
        if (_pressedTool is DocumentTool dt)
            dt.Finish();
        _pressedTool = null;
    }

    private (int X, int Y)? HitTestSelectionHandle(RectangleInt32 area, Point screenPos)
    {
        var origin = Origin;
        double fZoom = Zoom;
        double left = (area.Left - origin.X) * fZoom;
        double top = (area.Top - origin.Y) * fZoom;
        double width = area.Width * fZoom;
        double height = area.Height * fZoom;
        bool showEdgeMidHandles = width >= 40 && height >= 40;

        const double hitRadiusSq = 26.0 * 26.0;
        double bestDistSq = hitRadiusSq;
        (int X, int Y)? best = null;

        for (int ix = -1; ix <= 1; ix++)
        for (int iy = -1; iy <= 1; iy++)
        {
            if (ix == 0 && iy == 0) continue;
            if (!showEdgeMidHandles && (ix == 0 || iy == 0)) continue;
            double hx = left + (ix + 1) * 0.5 * width;
            double hy = top + (iy + 1) * 0.5 * height;
            double dx = screenPos.X - hx;
            double dy = screenPos.Y - hy;
            double distSq = dx * dx + dy * dy;
            if (distSq <= bestDistSq)
            {
                bestDistSq = distSq;
                best = (ix, iy);
            }
        }
        return best;
    }

    private void UpdatePinchState(out Point mid, out double dist)
    {
        using var it = _activePointers.Values.GetEnumerator();
        it.MoveNext();
        var p1 = it.Current;
        it.MoveNext();
        var p2 = it.Current;
        mid = new Point((p1.X + p2.X) * 0.5, (p1.Y + p2.Y) * 0.5);
        double dx = p2.X - p1.X;
        double dy = p2.Y - p1.Y;
        dist = Math.Sqrt(dx * dx + dy * dy);
    }

    private static Point ClampWorldPoint(DocumentViewModel doc, Point worldPos) => new(
        Math.Clamp(worldPos.X, 0, Math.Max(0, doc.World.TilesWide - 0.001)),
        Math.Clamp(worldPos.Y, 0, Math.Max(0, doc.World.TilesHigh - 0.001)));

    private static void UpdateCursor(DocumentViewModel doc, Point worldPos)
    {
        int x = Math.Clamp((int)Math.Floor(worldPos.X), 0, Math.Max(0, doc.World.TilesWide - 1));
        int y = Math.Clamp((int)Math.Floor(worldPos.Y), 0, Math.Max(0, doc.World.TilesHigh - 1));
        doc.CursorTileCoordinate = new Point(x, y);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var bounds = new Rect(Bounds.Size);
        if (bounds.Width <= 0 || bounds.Height <= 0) return;

        // Ensure Avalonia pointer hit-testing covers the entire viewport.
        context.FillRectangle(Brushes.Transparent, bounds);

        // Resolve palette, filter mask, paste/selection/chest snapshots, and DPI scaling on UI thread.
        var palette = _document == null ? null : WorldPalettes.Get(_document.Layers.ColorMode);
        var mask = _document == null ? default : ViewportMask.From(_document);
        PasteSnapshot? pasteSnap = _document?.Paste is { } p
            ? new PasteSnapshot(
                p.X, p.Y, p.Width, p.Height, p.Buffer,
                new PasteOptionsSnapshot(
                    p.Options.PasteOverTiles, p.Options.PasteEmpty,
                    p.Options.PasteTiles, p.Options.PasteSprites,
                    p.Options.PasteWalls, p.Options.PasteLiquids, p.Options.PasteWires),
                _document.InstantPaste)
            : null;
        RectangleInt32? selectionSnap = _document is { Selection.IsActive: true } sDoc &&
                                        sDoc.Selection.SelectionArea is { Width: > 0, Height: > 0 } selArea
            ? selArea
            : null;
        Vector2Int32? selectedChestPos = _document?.Inspection.SelectedObject is Chest chest
            ? new Vector2Int32(chest.X, chest.Y)
            : null;
        float renderScale = (float)(TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0);
        if (_document != null && _document.Layers.ShowBuffRadii && !_buffsLoaded)
        {
            _buffCache.RebuildFromWorld(_document.World);
            _buffsLoaded = true;
        }
        context.Custom(new ViewportDrawOp(this, bounds, _document, palette, mask, pasteSnap, selectionSnap, selectedChestPos, renderScale, Origin, Zoom));
    }

    private readonly record struct PasteOptionsSnapshot(
        bool PasteOverTiles, bool PasteEmpty, bool PasteTiles, bool PasteSprites,
        bool PasteWalls, bool PasteLiquids, bool PasteWires);

    private sealed record PasteSnapshot(
        int X, int Y, int Width, int Height,
        TEdit.Editor.Clipboard.ClipboardBuffer Buffer,
        PasteOptionsSnapshot Options,
        bool InstantPaste);

    private sealed class ViewportDrawOp(
        SkiaWorldRenderBox owner,
        Rect bounds,
        DocumentViewModel? doc,
        PixelMap.Palette? palette,
        ViewportMask mask,
        PasteSnapshot? pasteSnap,
        RectangleInt32? selectionSnap,
        Vector2Int32? selectedChestPos,
        float renderScale,
        Point origin,
        double zoom) : ICustomDrawOperation
    {
        public Rect Bounds { get; } = bounds;
        public bool HitTest(Point p) => Bounds.Contains(p);
        public bool Equals(ICustomDrawOperation? other) => false;
        public void Dispose() { }

        public void Render(ImmediateDrawingContext context)
        {
            var leaseFeature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
            if (leaseFeature == null) return;

            using var lease = leaseFeature.Lease();
            var targetCanvas = lease.SkCanvas;
            var grContext = lease.GrContext;
            float scale = Math.Max(1f, renderScale);
            int pxW = Math.Max(1, (int)MathF.Ceiling((float)Bounds.Width * scale));
            int pxH = Math.Max(1, (int)MathF.Ceiling((float)Bounds.Height * scale));
            var targetSize = new PixelSize(pxW, pxH);

            lock (owner._frameGate)
            {
                if (owner._frameSurface != null &&
                    (owner._frameSize != targetSize || !ReferenceEquals(owner._frameGrContext, grContext)))
                {
                    owner._frameSurface.Dispose();
                    owner._frameSurface = null;
                    owner._frameDirty = true;
                }

                if (owner._frameSurface == null)
                {
                    var info = new SKImageInfo(pxW, pxH, SKColorType.Rgba8888, SKAlphaType.Premul);
                    owner._frameSurface = (grContext != null ? SKSurface.Create(grContext, false, info) : null)
                                          ?? SKSurface.Create(info);
                    owner._frameGrContext = grContext;
                    owner._frameSize = targetSize;
                    owner._frameDirty = true;
                }

                DocumentViewModel? prevDoc = null;
                owner._lastRenderedDoc?.TryGetTarget(out prevDoc);
                bool stateChanged = !ReferenceEquals(prevDoc, doc) ||
                                    owner._lastRenderedOrigin != origin ||
                                    Math.Abs(owner._lastRenderedZoom - zoom) > 1e-6;

                if (owner._frameSurface != null)
                {
                    if (owner._frameDirty || stateChanged)
                    {
                        owner._frameDirty = false;
                        owner._lastRenderedDoc = doc != null ? new WeakReference<DocumentViewModel>(doc) : null;
                        owner._lastRenderedOrigin = origin;
                        owner._lastRenderedZoom = zoom;

                        var fc = owner._frameSurface.Canvas;
                        fc.Save();
                        try
                        {
                            fc.Scale(scale);
                            RenderScene(fc);
                        }
                        finally
                        {
                            fc.Restore();
                            fc.Flush();
                        }
                    }

                    targetCanvas.Save();
                    try
                    {
                        targetCanvas.ClipRect(SKRect.Create((float)Bounds.Width, (float)Bounds.Height));
                        targetCanvas.Scale(1f / scale);
                        owner._frameSurface.Draw(targetCanvas, 0, 0, null);
                    }
                    finally
                    {
                        targetCanvas.Restore();
                    }
                    return;
                }
            }

            // Software fallback if offscreen surface allocation failed
            targetCanvas.Save();
            try
            {
                RenderScene(targetCanvas);
            }
            finally
            {
                targetCanvas.Restore();
            }
        }

        private void RenderScene(SKCanvas canvas)
        {
            canvas.Save();
            try
            {
                canvas.ClipRect(SKRect.Create((float)Bounds.Width, (float)Bounds.Height));
                canvas.Clear(new SKColor(32, 32, 32));

                if (doc == null)
                    return;

                var world = doc.World;
                var layers = doc.Layers;
                int sig = ComputeLayerSignature(layers);
                if (owner._layerSignature != sig || !ReferenceEquals(owner._cachedPalette, palette) || !owner._cachedMask.Equals(mask))
                {
                    owner.ClearChunks();
                    owner._layerSignature = sig;
                    owner._cachedPalette = palette;
                    owner._cachedMask = mask;
                }

            float fZoom = (float)zoom;
            float left = (float)origin.X;
            float top = (float)origin.Y;
            float viewW = (float)Bounds.Width;
            float viewH = (float)Bounds.Height;

            int minTx = Math.Max(0, (int)MathF.Floor(left));
            int minTy = Math.Max(0, (int)MathF.Floor(top));
            int maxTx = Math.Min(world.TilesWide, (int)MathF.Ceiling(left + viewW / fZoom));
            int maxTy = Math.Min(world.TilesHigh, (int)MathF.Ceiling(top + viewH / fZoom));

            int cx0 = minTx / ChunkSize;
            int cy0 = minTy / ChunkSize;
            int cx1 = Math.Max(cx0, (maxTx - 1) / ChunkSize);
            int cy1 = Math.Max(cy0, (maxTy - 1) / ChunkSize);
            var sampling = new SKSamplingOptions(SKFilterMode.Nearest);
            float physicalZoom = fZoom * Math.Max(1f, renderScale);
            bool showRealTextures = layers.ShowTextures &&
                                    fZoom >= 2.25f &&
                                    physicalZoom > layers.TextureVisibilityZoomLevel &&
                                    AppTextures.IsAvailable;

            if (showRealTextures)
            {
                lock (owner._cacheGate)
                {
                    owner._textureAtlas.DrawTexturedView(
                        canvas, world, layers, selectedChestPos,
                        left, top, fZoom, viewW, viewH, minTx, minTy, maxTx, maxTy, mask);
                }
            }
            else
            {
                lock (owner._cacheGate)
                {
                // Always draw fast LOD overview first so giant worlds open instantaneously (<15ms).
                var overview = owner.EnsureOverview(doc, palette, mask);
                canvas.DrawImage(overview,
                    new SKRect(-left * fZoom, -top * fZoom, (world.TilesWide - left) * fZoom, (world.TilesHigh - top) * fZoom),
                    sampling);

                // Overlay crisp 1:1 128x128 chunks progressively with a per-frame build budget so UI never stalls.
                // Skip the overlay when the viewport alone would exceed the chunk cache budget; the LOD overview
                // already covers that zoom level and this keeps memory bounded on huge worlds.
                long visibleChunkCount = (long)(cx1 - cx0 + 1) * (cy1 - cy0 + 1);
                if (fZoom >= 0.35f && visibleChunkCount <= MaxCachedChunks)
                {
                    int builtThisFrame = 0;
                    const int MaxChunksPerFrame = 4;
                    bool hasMissing = false;

                    for (int cy = cy0; cy <= cy1; cy++)
                    {
                        int wy = cy * ChunkSize;
                        if (wy >= world.TilesHigh) break;
                        int ch = Math.Min(ChunkSize, world.TilesHigh - wy);

                        for (int cx = cx0; cx <= cx1; cx++)
                        {
                            int wx = cx * ChunkSize;
                            if (wx >= world.TilesWide) break;
                            int cw = Math.Min(ChunkSize, world.TilesWide - wx);

                            SKImage? img;
                            if (owner._chunks.TryGetValue((cx, cy), out var cachedChunk))
                            {
                                owner._chunks[(cx, cy)] = (cachedChunk.Image, ++owner._chunkStamp);
                                img = cachedChunk.Image;
                            }
                            else
                            {
                                if (builtThisFrame >= MaxChunksPerFrame)
                                {
                                    hasMissing = true;
                                    continue;
                                }
                                img = owner.GetOrBuildChunk(doc, cx, cy, palette, mask);
                                builtThisFrame++;
                            }

                            float sx = (wx - left) * fZoom;
                            float sy = (wy - top) * fZoom;
                            canvas.DrawImage(img, new SKRect(sx, sy, sx + cw * fZoom, sy + ch * fZoom), sampling);
                        }
                    }

                    owner.EvictChunksIfNeeded(cx0, cy0, cx1, cy1);
                    if (hasMissing)
                        owner.ScheduleMoreChunks();
                }
                }
            }

            // World border & playable world bounds inset (640px = 40 tiles)
            if (layers.ShowWorldBorder)
            {
                DrawPlayableWorldBorder(canvas, world, layers.WorldBorderOverlay, left, top, fZoom);
            }

            // Buff radii overlay (campfires, heart lanterns, sunflowers, etc.)
            if (layers.ShowBuffRadii && owner._buffsLoaded)
            {
                DrawBuffRadiiOverlay(canvas, owner._buffCache, left, top, fZoom, minTx, minTy, maxTx, maxTy);
            }

            // Debug NBT overlay (Chests = Gold, Signs = Cyan, TileEntities = Magenta)
            if (layers.ShowNbtOverlay)
            {
                DrawNbtOverlay(canvas, world, left, top, fZoom, minTx, minTy, maxTx, maxTy);
            }

            // Subtle TEdit-style dashed minor grid + solid accent lines every 4 tiles (matching WorldGrid)
            if (layers.ShowGrid && fZoom >= 4f && physicalZoom > layers.TextureVisibilityZoomLevel)
            {
                int sxStep = WorldGrid.ClampSpacing(layers.GridSpacingX);
                int syStep = WorldGrid.ClampSpacing(layers.GridSpacingY);
                int ox = WorldGrid.ClampOffset(layers.GridOffsetX);
                int oy = WorldGrid.ClampOffset(layers.GridOffsetY);

                byte minorAlpha = (byte)Math.Clamp((physicalZoom - layers.TextureVisibilityZoomLevel) * 3f + 16f, 16f, 34f);
                byte accentAlpha = (byte)Math.Clamp(minorAlpha * 2, 32f, 64f);
                float gx0 = Math.Max(0, (minTx - left) * fZoom);
                float gx1 = Math.Min(viewW, (maxTx - left) * fZoom);
                float gy0 = Math.Max(0, (minTy - top) * fZoom);
                float gy1 = Math.Min(viewH, (maxTy - top) * fZoom);
                float dashLen = Math.Max(2f, fZoom * 0.22f);

                using var dashEffect = SKPathEffect.CreateDash([dashLen, dashLen], 0f);
                using var minorGrid = new SKPaint { Style = SKPaintStyle.Stroke, Color = new SKColor(220, 225, 235, minorAlpha), StrokeWidth = 1f, PathEffect = dashEffect };
                using var accentGrid = new SKPaint { Style = SKPaintStyle.Stroke, Color = new SKColor(220, 225, 235, accentAlpha), StrokeWidth = 1f };

                for (int tx = WorldGrid.FirstLineAtOrAfter(minTx, sxStep, ox); tx <= maxTx; tx += sxStep)
                {
                    float sx = (tx - left) * fZoom;
                    bool isAccent = WorldGrid.IsAccent(tx, sxStep, ox);
                    canvas.DrawLine(sx, gy0, sx, gy1, isAccent ? accentGrid : minorGrid);
                }
                for (int ty = WorldGrid.FirstLineAtOrAfter(minTy, syStep, oy); ty <= maxTy; ty += syStep)
                {
                    float sy = (ty - top) * fZoom;
                    bool isAccent = WorldGrid.IsAccent(ty, syStep, oy);
                    canvas.DrawLine(gx0, sy, gx1, sy, isAccent ? accentGrid : minorGrid);
                }
            }

            // Spawn, Dungeon, Team Spawns & NPC markers
            if (layers.ShowPoints)
            {
                DrawMarker(canvas, world.SpawnX, world.SpawnY, left, top, fZoom, new SKColor(72, 232, 128), Language.tool_point_spawn);
                if (world.DungeonX > 0 && world.DungeonY > 0)
                    DrawMarker(canvas, world.DungeonX, world.DungeonY, left, top, fZoom, new SKColor(96, 176, 255), Language.tool_point_dungeon);
                if (world.TeamBasedSpawnsSeed)
                {
                    ReadOnlySpan<SKColor> teamColors =
                    [
                        new(236, 240, 241), new(231, 76, 60), new(46, 204, 113),
                        new(52, 152, 219), new(241, 196, 15), new(233, 30, 158)
                    ];
                    int teamCount = Math.Min(teamColors.Length, world.TeamSpawns.Count);
                    for (int i = 0; i < teamCount; i++)
                    {
                        var tp = world.TeamSpawns[i];
                        if ((tp.X == 0 && tp.Y == 0) || (tp.X == world.SpawnX && tp.Y == world.SpawnY)) continue;
                        string teamName = i < World.TeamNames.Length
                            ? (Language.ResourceManager.GetString("player_stats_team_" + World.TeamNames[i].ToLowerInvariant(), Language.Culture) ?? World.TeamNames[i])
                            : (i + 1).ToString();
                        DrawMarker(canvas, tp.X, tp.Y, left, top, fZoom, teamColors[i], string.Format(Language.tool_point_team_format, teamName));
                    }
                }
                foreach (var npc in world.NPCs)
                {
                    if (npc.IsHomeless || (npc.Home.X == 0 && npc.Home.Y == 0)) continue;
                    float nx = (npc.Home.X + 0.5f - left) * fZoom;
                    float ny = (npc.Home.Y + 0.5f - top) * fZoom;
                    if (nx < -32 || nx > viewW + 32 || ny < -32 || ny > viewH + 32) continue;
                    DrawMarker(canvas, npc.Home.X, npc.Home.Y, left, top, fZoom, new SKColor(255, 210, 88), npc.DisplayName);
                }
            }

            // Wire trace highlight
            if (doc.ToolSelection.WireTraceHighlight is { Count: > 0 } trace)
            {
                var wc = doc.ToolSelection.WireTraceColor switch
                {
                    1 => new SKColor(255, 80, 80, 120),
                    2 => new SKColor(80, 140, 255, 120),
                    3 => new SKColor(80, 255, 96, 120),
                    4 => new SKColor(255, 224, 64, 120),
                    _ => new SKColor(255, 255, 255, 120)
                };
                using var tracePaint = new SKPaint { Style = SKPaintStyle.Fill, Color = wc };
                foreach (var pt in trace)
                {
                    if (pt.X < minTx || pt.X >= maxTx || pt.Y < minTy || pt.Y >= maxTy) continue;
                    canvas.DrawRect((pt.X - left) * fZoom, (pt.Y - top) * fZoom, Math.Max(1f, fZoom), Math.Max(1f, fZoom), tracePaint);
                }
            }

            // Active search / inspection result target ring
            if (doc.Inspection.CurrentResult is { } inspResult)
            {
                float rx = (inspResult.X + 0.5f - left) * fZoom;
                float ry = (inspResult.Y + 0.5f - top) * fZoom;
                float size = Math.Clamp(fZoom * 3f, 24f, 48f);
                using var resPaint = new SKPaint { Style = SKPaintStyle.Stroke, Color = new SKColor(255, 64, 64), StrokeWidth = 2.5f };
                canvas.DrawRect(rx - size * 0.5f, ry - size * 0.5f, size, size, resPaint);
            }

            // Paste / schematic preview overlay (rendered from UI-thread snapshot to avoid tearing)
            if (pasteSnap is { } paste)
            {
                DrawPastePreview(canvas, world, paste, left, top, fZoom, minTx, minTy, maxTx, maxTy);
            }

            // Selection rectangle + corner/edge resize handles (visible in Selection tool)
            if (selectionSnap is { } sel)
            {
                var rect = new SKRect(
                    (sel.X - left) * fZoom,
                    (sel.Y - top) * fZoom,
                    (sel.X + sel.Width - left) * fZoom,
                    (sel.Y + sel.Height - top) * fZoom);
                using var fill = new SKPaint { Style = SKPaintStyle.Fill, Color = new SKColor(56, 152, 255, 55) };
                using var stroke = new SKPaint { Style = SKPaintStyle.Stroke, Color = new SKColor(102, 184, 255), StrokeWidth = 2f };
                canvas.DrawRect(rect, fill);
                canvas.DrawRect(rect, stroke);

                if (pasteSnap == null && doc.ToolSelection.ActiveTool is SelectTool)
                {
                    bool showEdgeMids = rect.Width >= 40f && rect.Height >= 40f;
                    float h = 6.5f;
                    using var handleFill = new SKPaint { Style = SKPaintStyle.Fill, Color = SKColors.White };
                    using var handleStroke = new SKPaint { Style = SKPaintStyle.Stroke, Color = new SKColor(24, 96, 192), StrokeWidth = 1.75f };
                    for (int i = 0; i <= 2; i++)
                    for (int j = 0; j <= 2; j++)
                    {
                        if (i == 1 && j == 1) continue;
                        if (!showEdgeMids && (i == 1 || j == 1)) continue;
                        float hx = rect.Left + i * rect.Width * 0.5f;
                        float hy = rect.Top + j * rect.Height * 0.5f;
                        var hr = new SKRect(hx - h, hy - h, hx + h, hy + h);
                        canvas.DrawRoundRect(hr, 2f, 2f, handleFill);
                        canvas.DrawRoundRect(hr, 2f, 2f, handleStroke);
                    }
                }
            }

            // Active tool previews (wire routing, Shift straight-line, Sprite2 footprint, Point target, Brush, Pencil/Fill/Picker)
            if (pasteSnap == null && !owner._forcePanMode)
            {
                var tools = doc.ToolSelection;
                var cur = doc.CursorTileCoordinate;
                int curX = (int)cur.X;
                int curY = (int)cur.Y;

                // 1. Wire / platform routing preview
                if (tools.IsRouting && tools.RouteAnchor is { } anchor)
                {
                    var picker = tools.TilePicker;
                    var routeColor = !tools.ShowWires ? SKColors.White
                        : picker.RedWireActive ? new SKColor(255, 80, 80)
                        : picker.BlueWireActive ? new SKColor(30, 144, 255)
                        : picker.GreenWireActive ? new SKColor(50, 220, 96)
                        : new SKColor(255, 224, 64);
                    using var routeFill = new SKPaint { Style = SKPaintStyle.Fill, Color = routeColor.WithAlpha(140) };
                    using var anchorStroke = new SKPaint { Style = SKPaintStyle.Stroke, Color = routeColor, StrokeWidth = 2f };
                    foreach (var pt in tools.CalculateRoute(new Vector2Int32(curX, curY)))
                    {
                        if (pt.X < minTx || pt.X >= maxTx || pt.Y < minTy || pt.Y >= maxTy) continue;
                        canvas.DrawRect((pt.X - left) * fZoom, (pt.Y - top) * fZoom, Math.Max(1f, fZoom), Math.Max(1f, fZoom), routeFill);
                    }
                    canvas.DrawRect((anchor.X - left) * fZoom, (anchor.Y - top) * fZoom, Math.Max(2f, fZoom), Math.Max(2f, fZoom), anchorStroke);
                }

                // 2. Active Shift straight-line preview for StrokeTool (Pencil/Brush/Hammer/Morph)
                if (owner._strokeLineStart is { } lineStart && owner._strokeLineEnd is { } lineEnd)
                {
                    var lineColor = tools.TilePicker.IsEraser ? new SKColor(255, 96, 64, 180) : new SKColor(255, 255, 255, 190);
                    using var lineFill = new SKPaint { Style = SKPaintStyle.Fill, Color = lineColor.WithAlpha(110) };
                    using var lineGuide = new SKPaint { Style = SKPaintStyle.Stroke, Color = lineColor, StrokeWidth = 2f, IsAntialias = true };
                    foreach (var pt in TEdit.Geometry.Shape.DrawLineTool(lineStart, lineEnd))
                    {
                        if (pt.X < minTx || pt.X >= maxTx || pt.Y < minTy || pt.Y >= maxTy) continue;
                        canvas.DrawRect((pt.X - left) * fZoom, (pt.Y - top) * fZoom, Math.Max(1f, fZoom), Math.Max(1f, fZoom), lineFill);
                    }
                    canvas.DrawLine(
                        (lineStart.X + 0.5f - left) * fZoom, (lineStart.Y + 0.5f - top) * fZoom,
                        (lineEnd.X + 0.5f - left) * fZoom, (lineEnd.Y + 0.5f - top) * fZoom, lineGuide);
                }

                // 3. Tool cursor / footprint preview
                if (tools.ActiveToolName == "Sprite2" && doc.Inspection.Sprites?.SelectedStyle is { } sprite)
                {
                    var rect = new SKRect(
                        (curX - left) * fZoom,
                        (curY - top) * fZoom,
                        (curX + Math.Max(1, (int)sprite.SizeTiles.X) - left) * fZoom,
                        (curY + Math.Max(1, (int)sprite.SizeTiles.Y) - top) * fZoom);
                    using var fill = new SKPaint { Style = SKPaintStyle.Fill, Color = new SKColor(255, 255, 255, 48) };
                    using var stroke = new SKPaint { Style = SKPaintStyle.Stroke, Color = SKColors.White, StrokeWidth = 1.75f };
                    canvas.DrawRect(rect, fill);
                    canvas.DrawRect(rect, stroke);
                }
                else if (tools.ActiveTool is PointTool && tools.SelectedPoint is { } selectedPt)
                {
                    float px = (curX + 0.5f - left) * fZoom;
                    float py = (curY + 0.5f - top) * fZoom;
                    using var cross = new SKPaint { Style = SKPaintStyle.Stroke, Color = new SKColor(255, 230, 96, 220), StrokeWidth = 2f, IsAntialias = true };
                    canvas.DrawLine(px - 12f, py, px + 12f, py, cross);
                    canvas.DrawLine(px, py - 12f, px, py + 12f, cross);
                    canvas.DrawCircle(px, py, 7f, cross);
                    DrawMarker(canvas, curX, curY, left, top, fZoom, new SKColor(255, 230, 96), selectedPt.Label);
                }
                else if (tools.ActiveTool is AreaTool)
                {
                    var b = tools.Brush;
                    var tint = tools.TilePicker.IsEraser ? new SKColor(255, 86, 48, 220) : new SKColor(255, 255, 255, 200);
                    var rect = new SKRect(
                        (curX + 0.5f - b.Width * 0.5f - left) * fZoom,
                        (curY + 0.5f - b.Height * 0.5f - top) * fZoom,
                        (curX + 0.5f + b.Width * 0.5f - left) * fZoom,
                        (curY + 0.5f + b.Height * 0.5f - top) * fZoom);
                    using var stroke = new SKPaint { Style = SKPaintStyle.Stroke, Color = tint, StrokeWidth = 1.75f };
                    if (b.Shape == BrushShape.Round) canvas.DrawOval(rect, stroke);
                    else canvas.DrawRect(rect, stroke);

                    if (b.IsOutline && b.Width > b.Outline * 2 && b.Height > b.Outline * 2)
                    {
                        var inner = new SKRect(
                            (curX + 0.5f - (b.Width - b.Outline * 2) * 0.5f - left) * fZoom,
                            (curY + 0.5f - (b.Height - b.Outline * 2) * 0.5f - top) * fZoom,
                            (curX + 0.5f + (b.Width - b.Outline * 2) * 0.5f - left) * fZoom,
                            (curY + 0.5f + (b.Height - b.Outline * 2) * 0.5f - top) * fZoom);
                        using var innerStroke = new SKPaint { Style = SKPaintStyle.Stroke, Color = tint.WithAlpha(120), StrokeWidth = 1.25f };
                        if (b.Shape == BrushShape.Round) canvas.DrawOval(inner, innerStroke);
                        else canvas.DrawRect(inner, innerStroke);
                    }
                }
                else if (tools.ActiveTool is PencilTool or FillTool or PickerTool)
                {
                    var tint = tools.TilePicker.IsEraser && tools.ActiveTool is PencilTool
                        ? new SKColor(255, 86, 48)
                        : SKColors.White;
                    var tileRect = new SKRect(
                        (curX - left) * fZoom,
                        (curY - top) * fZoom,
                        (curX + 1 - left) * fZoom,
                        (curY + 1 - top) * fZoom);
                    using var fill = new SKPaint { Style = SKPaintStyle.Fill, Color = tint.WithAlpha(55) };
                    using var stroke = new SKPaint { Style = SKPaintStyle.Stroke, Color = tint.WithAlpha(220), StrokeWidth = 1.5f };
                    canvas.DrawRect(tileRect, fill);
                    canvas.DrawRect(tileRect, stroke);
                }
            }

            }
            catch (Exception ex)
            {
                global::Android.Util.Log.Error("TEditSkia", ex.ToString());
            }
            finally
            {
                canvas.Restore();
            }
        }

        private static void DrawMarker(SKCanvas canvas, int wx, int wy, float left, float top, float zoom, SKColor color, string label)
        {
            float sx = (wx + 0.5f - left) * zoom;
            float sy = (wy + 0.5f - top) * zoom;
            using var fill = new SKPaint { Style = SKPaintStyle.Fill, Color = color, IsAntialias = true };
            using var ring = new SKPaint { Style = SKPaintStyle.Stroke, Color = SKColors.Black, StrokeWidth = 2f, IsAntialias = true };
            canvas.DrawCircle(sx, sy, 6f, fill);
            canvas.DrawCircle(sx, sy, 6f, ring);

            using var font = new SKFont { Size = 12f };
            using var bg = new SKPaint { Style = SKPaintStyle.Fill, Color = new SKColor(15, 17, 22, 200) };
            using var txt = new SKPaint { Color = color, IsAntialias = true };
            float tw = font.MeasureText(label);
            canvas.DrawRoundRect(new SKRect(sx + 9f, sy - 11f, sx + 17f + tw, sy + 7f), 4f, 4f, bg);
            canvas.DrawText(label, sx + 13f, sy + 2f, SKTextAlign.Left, font, txt);
        }

        private static void DrawPastePreview(
            SKCanvas canvas, World world, PasteSnapshot paste,
            float left, float top, float zoom, int minTx, int minTy, int maxTx, int maxTy)
        {
            if (paste.Width <= 0 || paste.Height <= 0 || paste.Buffer.Size.X <= 0 || paste.Buffer.Size.Y <= 0)
                return;

            int px0 = Math.Max(0, minTx - paste.X);
            int py0 = Math.Max(0, minTy - paste.Y);
            int px1 = Math.Min(paste.Width, maxTx - paste.X);
            int py1 = Math.Min(paste.Height, maxTy - paste.Y);

            int step = Math.Max(1, (int)MathF.Ceiling(1f / Math.Max(0.05f, zoom)));
            var options = paste.Options;
            var size = paste.Buffer.Size;
            bool instantPaste = paste.InstantPaste;

            if (px1 > px0 && py1 > py0)
            {
                using var fill = new SKPaint { Style = SKPaintStyle.Fill, IsAntialias = false };
                for (int y = py0; y < py1; y += step)
                {
                    int wy = paste.Y + y;
                    if (wy < 0 || wy >= world.TilesHigh) continue;
                    int sy = (int)((long)y * size.Y / paste.Height);
                    for (int x = px0; x < px1; x += step)
                    {
                        int wx = paste.X + x;
                        if (wx < 0 || wx >= world.TilesWide) continue;
                        if (!options.PasteOverTiles && !world.Tiles[wx, wy].IsEmpty) continue;

                        var tile = paste.Buffer.Tiles[(int)((long)x * size.X / paste.Width), sy];
                        bool framed = WorldConfiguration.GetTileProperties(tile.Type).IsFramed;
                        if (framed && (size.X != paste.Width || size.Y != paste.Height)) tile.ClearTile();
                        if (tile.IsEmpty && !options.PasteEmpty) continue;
                        if (!(framed ? options.PasteSprites : options.PasteTiles)) tile.IsActive = false;
                        if (!options.PasteWalls) tile.Wall = 0;
                        if (!options.PasteLiquids) tile.LiquidAmount = 0;
                        if (!options.PasteWires) tile.WireRed = tile.WireGreen = tile.WireBlue = tile.WireYellow = false;

                        var c = PixelMap.GetTileColor(tile, default);
                        if (c.A == 0) continue;
                        fill.Color = new SKColor(c.R, c.G, c.B, 210);
                        canvas.DrawRect((wx - left) * zoom, (wy - top) * zoom, Math.Max(1f, step * zoom), Math.Max(1f, step * zoom), fill);
                    }
                }
            }

            var box = new SKRect(
                (paste.X - left) * zoom,
                (paste.Y - top) * zoom,
                (paste.X + paste.Width - left) * zoom,
                (paste.Y + paste.Height - top) * zoom);
            using var darkBorder = new SKPaint { Style = SKPaintStyle.Stroke, Color = SKColors.Black, StrokeWidth = 3f };
            using var dash = SKPathEffect.CreateDash([8f, 6f], 0f);
            using var lightBorder = new SKPaint { Style = SKPaintStyle.Stroke, Color = SKColors.White, StrokeWidth = 2f, PathEffect = dash };
            canvas.DrawRect(box, darkBorder);
            canvas.DrawRect(box, lightBorder);

            if (!instantPaste && box.Width >= 14f && box.Height >= 14f)
            {
                float h = 8f;
                using var handleFill = new SKPaint { Style = SKPaintStyle.Fill, Color = SKColors.White };
                using var handleStroke = new SKPaint { Style = SKPaintStyle.Stroke, Color = SKColors.Black, StrokeWidth = 1.75f };
                for (int i = 0; i <= 2; i++)
                for (int j = 0; j <= 2; j++)
                {
                    if (i == 1 && j == 1) continue;
                    float cx = box.Left + i * box.Width * 0.5f;
                    float cy = box.Top + j * box.Height * 0.5f;
                    var hr = new SKRect(cx - h, cy - h, cx + h, cy + h);
                    canvas.DrawRoundRect(hr, 2f, 2f, handleFill);
                    canvas.DrawRoundRect(hr, 2f, 2f, handleStroke);
                }
            }
        }

        private static void DrawBuffRadiiOverlay(
            SKCanvas canvas, BuffTileCache buffCache,
            float left, float top, float zoom, int minTx, int minTy, int maxTx, int maxTy)
        {
            using var fill = new SKPaint { Style = SKPaintStyle.Fill };
            using var stroke = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(1f, zoom * 0.25f) };
            using var emitter = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(1f, zoom * 0.14f) };

            foreach (var entry in buffCache.Entries)
            {
                float zLeft = entry.CenterX - entry.HalfW;
                float zTop = entry.CenterY - entry.HalfH;
                float zRight = entry.CenterX + entry.HalfW;
                float zBottom = entry.CenterY + entry.HalfH;
                if (zRight < minTx || zLeft > maxTx || zBottom < minTy || zTop > maxTy)
                    continue;

                var rect = new SKRect(
                    (zLeft - left) * zoom,
                    (zTop - top) * zoom,
                    (zRight - left) * zoom,
                    (zBottom - top) * zoom);
                var bc = entry.Color;
                fill.Color = new SKColor(bc.R, bc.G, bc.B, bc.A);
                stroke.Color = new SKColor(bc.R, bc.G, bc.B, (byte)Math.Min(255, bc.A * 3));
                canvas.DrawRect(rect, fill);
                canvas.DrawRect(rect, stroke);

                emitter.Color = new SKColor(bc.R, bc.G, bc.B, (byte)Math.Min(255, bc.A * 16));
                canvas.DrawRect(new SKRect(
                    (entry.X - left) * zoom,
                    (entry.Y - top) * zoom,
                    (entry.X + entry.FrameW - left) * zoom,
                    (entry.Y + entry.FrameH - top) * zoom), emitter);
            }
        }

        private static void DrawNbtOverlay(
            SKCanvas canvas, World world,
            float left, float top, float zoom, int minTx, int minTy, int maxTx, int maxTy)
        {
            using var p = new SKPaint { Style = SKPaintStyle.Fill };
            float size = Math.Max(2f, zoom);

            p.Color = new SKColor(255, 200, 0, 200);
            foreach (var chest in world.Chests)
            {
                if (chest == null || chest.X < minTx || chest.X > maxTx || chest.Y < minTy || chest.Y > maxTy) continue;
                canvas.DrawRect((chest.X - left) * zoom, (chest.Y - top) * zoom, size, size, p);
            }

            p.Color = new SKColor(0, 220, 255, 200);
            foreach (var sign in world.Signs)
            {
                if (sign == null || sign.X < minTx || sign.X > maxTx || sign.Y < minTy || sign.Y > maxTy) continue;
                canvas.DrawRect((sign.X - left) * zoom, (sign.Y - top) * zoom, size, size, p);
            }

            p.Color = new SKColor(220, 0, 255, 200);
            foreach (var te in world.TileEntities)
            {
                if (te == null || te.PosX < minTx || te.PosX > maxTx || te.PosY < minTy || te.PosY > maxTy) continue;
                canvas.DrawRect((te.PosX - left) * zoom, (te.PosY - top) * zoom, size, size, p);
            }
        }

        private static void DrawPlayableWorldBorder(SKCanvas canvas, World world, bool shadeOverlay, float left, float top, float zoom)
        {
            float wLeft = -left * zoom;
            float wTop = -top * zoom;
            float wRight = (world.TilesWide - left) * zoom;
            float wBottom = (world.TilesHigh - top) * zoom;

            float worldW = world.TilesWide * 16f;
            float worldH = world.TilesHigh * 16f;
            float startX = float.IsFinite(world.LeftWorld) && float.IsFinite(world.RightWorld) && world.RightWorld > world.LeftWorld ? world.LeftWorld : 0f;
            float endX = float.IsFinite(world.LeftWorld) && float.IsFinite(world.RightWorld) && world.RightWorld > world.LeftWorld ? world.RightWorld : worldW;
            float startY = float.IsFinite(world.TopWorld) && float.IsFinite(world.BottomWorld) && world.BottomWorld > world.TopWorld ? world.TopWorld : 0f;
            float endY = float.IsFinite(world.TopWorld) && float.IsFinite(world.BottomWorld) && world.BottomWorld > world.TopWorld ? world.BottomWorld : worldH;

            float pLeft = ((MathF.Truncate(startX) + 640f) / 16f - left) * zoom;
            float pTop = ((MathF.Truncate(startY) + 640f) / 16f - top) * zoom;
            float pRight = ((MathF.Truncate(endX) - 640f) / 16f - left) * zoom;
            float pBottom = ((MathF.Truncate(endY) - 640f) / 16f - top) * zoom;

            if (shadeOverlay)
            {
                using var fill = new SKPaint { Style = SKPaintStyle.Fill, Color = new SKColor(0xA3, 0x3D, 0x3D, 0x90) };
                if (pTop > wTop) canvas.DrawRect(wLeft, wTop, wRight - wLeft, pTop - wTop, fill);
                if (wBottom > pBottom) canvas.DrawRect(wLeft, pBottom, wRight - wLeft, wBottom - pBottom, fill);
                if (pLeft > wLeft) canvas.DrawRect(wLeft, pTop, pLeft - wLeft, pBottom - pTop, fill);
                if (wRight > pRight) canvas.DrawRect(pRight, pTop, wRight - pRight, pBottom - pTop, fill);
            }
            else if (pRight > pLeft && pBottom > pTop)
            {
                using var stroke = new SKPaint { Style = SKPaintStyle.Stroke, Color = new SKColor(0xA3, 0x3D, 0x3D, 255), StrokeWidth = 1.5f };
                canvas.DrawRect(pLeft, pTop, pRight - pLeft, pBottom - pTop, stroke);
            }
        }
    }
}
