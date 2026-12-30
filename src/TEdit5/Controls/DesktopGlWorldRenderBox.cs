using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.OpenGL;
using Avalonia.Threading;
using Microsoft.Xna.Framework.Graphics;
using TEdit.Properties;
using TEdit.Render;
using TEdit.View;
using TEdit5.Controls.WorldRenderEngine;
using TEdit5.Editor;
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Tools;
using Color = Microsoft.Xna.Framework.Color;
using Rectangle = Microsoft.Xna.Framework.Rectangle;

namespace TEdit5.Controls;

public sealed partial class DesktopGlWorldRenderBox : DesktopGlSurface
{
    internal static readonly Color ClearColor = new(32, 32, 32);
    internal event Action<bool, int, GlInterface, PixelSize, WorldTextures>? FrameDrawn;
    internal SelectionOutline? Outline { get; set; }
    internal ShapeHandles? Handles { get; set; }
    private DocumentViewModel? _document, _rendered;
    private PasteViewModel? _paste;
    private PasteDrag? _drag;
    private SpriteBatch? _batch;
    private WorldTextures? _textures;
    private WorldRenderXna? _layers;
    private WorldPixelChunks? _chunks;
    private RenderTarget2D? _filterTarget;
    private Effect? _darken;
    private readonly object _dirtyLock = new();
    private Rectangle? _dirty;
    private bool _settingsDirty;
    private Point _center;
    private string? _cameraPath;
    private Point? _pendingOrigin;
    private Point? _pan;
    private PointerPoint? _last;
    private IMouseTool? _pressedTool;
    private bool _hover;
    private KeyModifiers _lastModifiers;
    // The toolbar displays whole percentages. The map API accepts fractional zooms such as 0.125.
    private double? _mapZoom;
    private double Zoom => _mapZoom ?? (_document?.Zoom ?? 100) / 100.0;
    private Point Origin => new(_center.X - Bounds.Width / (2 * Zoom), _center.Y - Bounds.Height / (2 * Zoom));

    public DesktopGlWorldRenderBox()
    {
        ClipToBounds = true;
        Focusable = true;
        SizeChanged += (_, _) => RestoreOrigin();
        AttachedToVisualTree += (_, _) => BindDocument(DataContext as DocumentViewModel);
        DetachedFromVisualTree += (_, _) => BindDocument(null);
        DataContextChanged += (_, _) =>
        {
            if (VisualRoot != null) BindDocument(DataContext as DocumentViewModel);
        };
    }

    private void BindDocument(DocumentViewModel? doc)
    {
        if (_document == doc) return;
        CancelGesture();
        if (_document is { } old)
        {
            old.SaveCamera = null;
            old.Saved -= SaveCamera;
            SaveCamera();
            AppTextures.Changed -= RequestNextFrameRendering;
            WorldPalettes.Changed -= RequestNextFrameRendering;
            CancelExport();
            old.ExportSelection = null;
            old.ExportMapTilesAction = null;
            old.PanRequested = null;
            old.GetMapView = null;
            old.SetMapView = null;
            old.CaptureMapRegionAsync = null;
            old.SetFocusHandler(null);
            old.SetZoomHandler(null);
            old.TilesChanged -= TilesChanged;
            old.PropertyChanged -= Changed;
            old.World.PropertyChanged -= Changed;
            old.Layers.PropertyChanged -= Changed;
            old.Selection.PropertyChanged -= Changed;
            old.ToolSelection.MaskSettings.PropertyChanged -= Changed;
            old.ToolSelection.Settings.Selection.PropertyChanged -= Changed;
            old.Inspection.PropertyChanged -= Changed;
            old.ToolSelection.PropertyChanged -= Changed;
            old.ToolSelection.Brush.PropertyChanged -= Changed;
            old.ToolSelection.Drawing.PropertyChanged -= Changed;
            old.ToolSelection.Brush.BrushChanged -= BrushChanged;
        }
        Outline?.Clear();
        Handles?.Update(null, default, 1);
        _document = doc;
        _cameraPath = doc?.FilePath;
        _pendingOrigin = null;
        _mapZoom = null;
        ObservePaste(doc?.Paste);
        if (doc == null) return;
        AppTextures.Changed += RequestNextFrameRendering;
        WorldPalettes.Changed += RequestNextFrameRendering;
        doc.ExportSelection = ExportSelection;
        doc.ExportMapTilesAction = ExportTiles;
        doc.PanRequested = Pan;
        doc.GetMapView = GetMapView;
        doc.SetMapView = SetMapView;
        doc.CaptureMapRegionAsync = CaptureMapRegionAsync;
        doc.SaveCamera = SaveCamera;
        doc.Saved += SaveCamera;
        doc.TilesChanged += TilesChanged;
        doc.PropertyChanged += Changed;
        doc.World.PropertyChanged += Changed;
        doc.Layers.PropertyChanged += Changed;
        doc.Selection.PropertyChanged += Changed;
        doc.ToolSelection.MaskSettings.PropertyChanged += Changed;
        doc.ToolSelection.Settings.Selection.PropertyChanged += Changed;
        doc.Inspection.PropertyChanged += Changed;
        doc.ToolSelection.PropertyChanged += Changed;
        doc.ToolSelection.Brush.PropertyChanged += Changed;
        doc.ToolSelection.Drawing.PropertyChanged += Changed;
        doc.ToolSelection.Brush.BrushChanged += BrushChanged;
        _textures?.InvalidateBrush();
        doc.SetFocusHandler(CenterAt);
        doc.SetZoomHandler((direction, keyboard) =>
            ZoomAt(direction, keyboard && IsPointerOver ? _last?.Position : null, false));
        // A picker preference alone creates a state with zero zoom.
        if (doc.WorldViews.GetState(_cameraPath) is { Zoom: > 0 } state &&
            float.IsFinite(state.Zoom) && float.IsFinite(state.ScrollX) && float.IsFinite(state.ScrollY))
        {
            SetCameraZoom(doc, state.Zoom);
            _pendingOrigin = new Point(-state.ScrollX, -state.ScrollY);
            RestoreOrigin();
        }
        else CenterAt(doc.World.SpawnX, doc.World.SpawnY);
    }

    private void RestoreOrigin()
    {
        if (_pendingOrigin is not { } origin || _document is not { } doc ||
            Bounds.Width <= 0 || Bounds.Height <= 0) return;
        _pendingOrigin = null;
        // WPF stores the negative top-left tile in logical units. Keep at least one tile visible.
        double width = Bounds.Width / Zoom, height = Bounds.Height / Zoom;
        _center = new Point(Math.Clamp(origin.X, Math.Min(0, 1 - width), doc.World.TilesWide - 1) + width / 2,
            Math.Clamp(origin.Y, Math.Min(0, 1 - height), doc.World.TilesHigh - 1) + height / 2);
        RequestNextFrameRendering();
    }

    private void SaveCamera()
    {
        if (_document is not { } doc) return;
        var previous = _cameraPath;
        _cameraPath = doc.FilePath;
        if (_pendingOrigin != null || Bounds.Width <= 0 || Bounds.Height <= 0) return;
        var origin = Origin;
        // Save As ends the previous file's session and starts the new one at the same view.
        if (previous != _cameraPath)
            doc.WorldViews.SaveState(previous, (float)-origin.X, (float)-origin.Y, (float)Zoom);
        doc.WorldViews.SaveState(_cameraPath, (float)-origin.X, (float)-origin.Y, (float)Zoom);
        doc.WorldViews.Flush();
    }

    private void BrushChanged(object? sender, EventArgs args)
    {
        _textures?.InvalidateBrush();
        RequestNextFrameRendering();
    }

    private void ObservePaste(PasteViewModel? paste)
    {
        if (paste != null && _textures != null) _textures.Paste.Invalidate();
        _drag = null;
        if (_paste != null)
        {
            _paste.PropertyChanged -= Changed;
            _paste.Options.PropertyChanged -= Changed;
        }
        _paste = paste;
        if (_paste != null)
        {
            _paste.PropertyChanged += Changed;
            _paste.Options.PropertyChanged += Changed;
        }
    }

    private void Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => Changed(sender, e));
            return;
        }
        if (_document is not { } doc) return;
        if (_paste != null && (sender == _paste.Options || sender == _paste &&
            (_paste.LimitToSelection || _paste.Buffer.Coverage != null || !_paste.Options.PasteOverTiles || e.PropertyName is not (nameof(_paste.X) or nameof(_paste.Y)))))
            _textures?.Paste.Invalidate();
        if (sender == doc)
        {
            if (e.PropertyName == nameof(doc.ShowMaskPreview))
            {
                _settingsDirty = true;
                RequestNextFrameRendering();
                return;
            }
            if (e.PropertyName == nameof(doc.FilePath)) SaveCamera();
            if (e.PropertyName == nameof(doc.Zoom)) _mapZoom = null;
            if (e.PropertyName is null or "" or nameof(doc.Paste)) ObservePaste(doc.Paste);
            else if (e.PropertyName is not (nameof(doc.Zoom) or nameof(doc.CursorTileCoordinate) or nameof(doc.InstantPaste))) return;
        }
        if (sender == doc.Selection && _paste is { LimitToSelection: true }) _textures?.Paste.Invalidate();
        if (doc.ShowMaskPreview && sender == doc.ToolSelection.MaskSettings)
            _settingsDirty = true;
        if (sender == doc.Layers && e.PropertyName is (null or "" or nameof(LayerSettings.ShowWalls)
            or nameof(LayerSettings.ShowTiles) or nameof(LayerSettings.ShowLiquid) or nameof(LayerSettings.ShowCoatings)
            or nameof(LayerSettings.ShowRedWires) or nameof(LayerSettings.ShowBlueWires)
            or nameof(LayerSettings.ShowGreenWires) or nameof(LayerSettings.ShowYellowWires)
            or nameof(LayerSettings.FilterDarkenAmount)) || sender == doc.World ||
            (sender == doc.Inspection && e.PropertyName is null or "" or nameof(doc.Inspection.Filter)
                or nameof(doc.Inspection.IsFilterEnabled) or nameof(doc.Inspection.Results)))
            _settingsDirty = true;
        RequestNextFrameRendering();
    }

    private void TilesChanged(int x, int y, int height, int width)
    {
        var area = new Rectangle(x, y, Math.Max(1, width), Math.Max(1, height));
        lock (_dirtyLock)
        {
            if (_dirty is { } dirty)
            {
                _dirty = Rectangle.Union(dirty, area);
                return;
            }
            _dirty = area;
        }
        Dispatcher.UIThread.Post(RequestNextFrameRendering, DispatcherPriority.Render);
    }

    public void CenterAt(int x, int y)
    {
        _pendingOrigin = null;
        _center = new Point(x + .5, y + .5);
        RequestNextFrameRendering();
    }

    private void SetCameraZoom(DocumentViewModel doc, double zoom)
    {
        double requested = Math.Clamp(zoom, doc.MinZoom / 100.0, doc.MaxZoom / 100.0);
        doc.Zoom = (int)Math.Round(requested * 100);
        _mapZoom = requested;
    }

    private void SetMapView(int x, int y, float zoom)
    {
        if (_document is not { } doc || !float.IsFinite(zoom)) return;
        _pendingOrigin = null;
        SetCameraZoom(doc, zoom);
        // WPF SetMapView takes continuous camera coordinates, unlike tile focus from the minimap.
        _center = new Point(x, y);
        RequestNextFrameRendering();
    }

    private object GetMapView()
    {
        var origin = Origin;
        int x = Math.Max(0, (int)Math.Floor(origin.X)), y = Math.Max(0, (int)Math.Floor(origin.Y));
        var world = _document!.World;
        int right = Math.Min(world.TilesWide, (int)Math.Floor(origin.X) + (int)Math.Ceiling(Bounds.Width / Zoom));
        int bottom = Math.Min(world.TilesHigh, (int)Math.Floor(origin.Y) + (int)Math.Ceiling(Bounds.Height / Zoom));
        return new
        {
            zoom = Zoom, centerX = _center.X, centerY = _center.Y,
            bounds = new { X = x, Y = y, Width = Math.Max(0, right - x), Height = Math.Max(0, bottom - y) }
        };
    }

    private void Pan(int dx, int dy, bool fast)
    {
        if (_document is not { } doc) return;
        double distance = (fast ? 50 : 10) / Zoom;
        _center = new Point(Math.Clamp(_center.X + dx * distance, 0, doc.World.TilesWide),
            Math.Clamp(_center.Y + dy * distance, 0, doc.World.TilesHigh));
        RefreshTracked(doc);
        RequestNextFrameRendering();
    }

    protected override void Load(GraphicsDevice device)
    {
        _batch = new SpriteBatch(device, 2048);
        _textures = new WorldTextures(device);
    }

    protected override void Draw(GraphicsDevice device, GlInterface gl)
    {
        device.Clear(ClearColor);
        if (_document is not { } doc) return;
        if (_rendered != doc)
        {
            _layers?.Dispose();
            _layers = new WorldRenderXna(doc.World, _textures!, _batch!, doc.Layers);
            _chunks?.Dispose();
            _chunks = new WorldPixelChunks(device, doc);
            _rendered = doc;
        }
        Rectangle? dirty;
        lock (_dirtyLock) { dirty = _dirty; _dirty = null; }
        if (dirty is { } region)
        {
            BlendRules.ResetUVCache(doc.World, doc.TilePicker, region.X, region.Y, region.Width, region.Height);
            _chunks!.Invalidate(region);
            _layers!.Invalidate(region);
            if (_paste is { Options.PasteOverTiles: false } or { LimitToSelection: true } or { Buffer.Coverage: not null })
                _textures!.Paste.Invalidate();
        }
        if (_settingsDirty)
        {
            _chunks!.Dispose();
            _settingsDirty = false;
        }
        var origin = Origin;
        var before = device.Metrics.SpriteCount;
        float zoom = (float)(Zoom * Scale);
        _textures!.Refresh(doc.World.TwldData);
        _layers!.SetSelectedChest(doc.Inspection.SelectedObject as TEdit.Terraria.Chest);
        if (_paste == null) _textures.ClearPaste();
        if (_exportChunk != null) RenderExportChunk(device, doc);
        bool textured = doc.Layers.ShowTextures && zoom > doc.Layers.TextureVisibilityZoomLevel && AppTextures.IsAvailable;
        var mask = ViewportMask.From(doc);
        bool darken = textured && mask.IsDarken;
        if (!darken || _filterTarget?.Width != device.Viewport.Width || _filterTarget.Height != device.Viewport.Height)
        {
            _filterTarget?.Dispose();
            _filterTarget = null;
        }
        if (darken)
        {
            _filterTarget ??= new RenderTarget2D(device, device.Viewport.Width, device.Viewport.Height);
            device.SetRenderTarget(_filterTarget);
            device.Clear(ClearColor);
        }
        if (textured)
        {
            _layers!.Draw((float)origin.X, (float)origin.Y, zoom);
        }
        if (darken)
        {
            device.SetRenderTarget(null);
            _darken ??= WorldRenderXna.LoadEffect(device, "DarkenEffect.mgfxo");
            var vp = device.Viewport;
            _batch!.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone);
            _batch.Draw(_filterTarget!, Microsoft.Xna.Framework.Vector2.Zero, Color.White);
            _batch.End();
#if !TEDIT_BROWSER
            // Uploading new mask chunks can change the active GL texture. Rebind the world
            // sampler even when the same render target was used on the previous frame.
            device.Textures[1] = null;
#endif
            var parameters = _darken.Parameters;
            parameters["MatrixTransform"].SetValue(Microsoft.Xna.Framework.Matrix.CreateOrthographicOffCenter(
                0, vp.Width, vp.Height, 0, 0, -1));
            parameters["WorldTexture"].SetValue(_filterTarget);
            parameters["DarkenAmount"].SetValue(mask.Darken);
            parameters["DesaturateAmount"].SetValue(mask.Desaturate);
            _batch.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone, _darken);
            _chunks!.Draw(_batch, (float)origin.X, (float)origin.Y, zoom, true, mask);
            _batch.End();
        }
        _batch!.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
            DepthStencilState.None, RasterizerState.CullNone);
        if (!darken) _chunks!.Draw(_batch, (float)origin.X, (float)origin.Y, zoom, textured, mask);
        _layers!.DrawOverlays((float)origin.X, (float)origin.Y, zoom);
        WorldOverlays.Draw(doc, _batch, _textures, (float)origin.X, (float)origin.Y, zoom, _hover, textured: textured);
        _batch.End();
        Outline?.Update(doc.Selection, origin, Zoom, Bounds.Size);
        Handles?.Update(doc.ToolSelection.ShowShape && doc.ToolSelection.Drawing.Active ? doc.ToolSelection.Drawing : null, origin, Zoom);
        FrameDrawn?.Invoke(textured, (int)(device.Metrics.SpriteCount - before), gl,
            new PixelSize(device.Viewport.Width, device.Viewport.Height), _textures);
    }

    protected override void Unload()
    {
        CancelExport();
        _filterTarget?.Dispose();
        _filterTarget = null;
        _darken?.Dispose();
        _darken = null;
        _layers?.Dispose();
        _layers = null;
        _textures?.Dispose();
        _textures = null;
        _chunks?.Dispose();
        _chunks = null;
        _batch?.Dispose();
        _batch = null;
        _rendered = null;
    }

    private Point Track(PointerPoint point)
    {
        _last = point;
        var doc = _document!;
        var origin = Origin;
        int x = (int)Math.Floor(origin.X + point.Position.X / Zoom);
        int y = (int)Math.Floor(origin.Y + point.Position.Y / Zoom);
        bool wasHovering = _hover;
        _hover = new Rect(Bounds.Size).Contains(point.Position) && doc.World.ValidTileLocation(x, y);
        doc.CursorTileCoordinate = new Point(Math.Clamp(x, 0, doc.World.TilesWide - 1),
            Math.Clamp(y, 0, doc.World.TilesHigh - 1));
        if (_hover && doc.InstantPaste && doc.Paste is { } stamp)
        {
            stamp.X = x;
            stamp.Y = y;
        }
        // CursorTileCoordinate already schedules a draw when the tile changes.
        if (_hover != wasHovering || _pan != null) RequestNextFrameRendering();
        if (doc.ToolSelection.ActiveTool is ShapeTool shape && doc.Paste == null)
        {
            shape.Zoom = Zoom;
            return new(origin.X + point.Position.X / Zoom, origin.Y + point.Position.Y / Zoom);
        }
        return doc.CursorTileCoordinate;
    }

    private (PointerPoint Point, KeyModifiers Modifiers, bool HoldPan) ResolvePointer(PointerEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        if (TopLevel.GetTopLevel(this) is not Views.MainWindow window) return (point, e.KeyModifiers, false);
        var (left, right, pan, modifiers) = window.ResolvePointer(point, e.KeyModifiers);
        var props = point.Properties;
        if (left != props.IsLeftButtonPressed || right != props.IsRightButtonPressed || pan != props.IsMiddleButtonPressed)
        {
            var flags = RawInputModifiers.None;
            if (left) flags |= RawInputModifiers.LeftMouseButton;
            if (right) flags |= RawInputModifiers.RightMouseButton;
            if (pan) flags |= RawInputModifiers.MiddleMouseButton;
            point = new PointerPoint(point.Pointer, point.Position,
                new PointerPointProperties(flags, PointerUpdateKind.Other, props.Twist, props.Pressure,
                    props.XTilt, props.YTilt, props.ContactRect));
        }
        return (point, modifiers, window.IsPanHeld);
    }

    protected override async void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (e.Handled || _document is not { } doc) return;
        Focus();
        var (point, modifiers, holdPan) = ResolvePointer(e);
        _lastModifiers = modifiers;
        var tile = Track(point);
        bool pan = holdPan || point.Properties.IsMiddleButtonPressed;
        if (point.Properties.IsMiddleButtonPressed) _pan = point.Position;
        if (!pan && _pressedTool == null && _drag == null)
        {
            if (!point.Properties.IsLeftButtonPressed && !point.Properties.IsRightButtonPressed) return;
            if (doc.Paste is { } paste)
            {
                e.Handled = true;
                if (point.Properties.IsRightButtonPressed)
                {
                    paste.Cancel();
                    return;
                }
                if (!point.Properties.IsLeftButtonPressed) return;
                if (doc.InstantPaste)
                {
                    if (!_hover || doc.Operation != null) return;
                    try { await paste.StampAsync(); }
                    catch (Exception ex) { await DialogService.MessageAsync(this, Language.common_error, ex.Message); }
                    return;
                }
                var edge = PasteDrag.HitTest(paste, point.Position, Origin, Zoom, Scale);
                if (!_hover && edge == default) return;
                if (edge == default && (tile.X < paste.X || tile.X >= paste.X + paste.Width ||
                    tile.Y < paste.Y || tile.Y >= paste.Y + paste.Height))
                {
                    paste.X = (int)tile.X;
                    paste.Y = (int)tile.Y;
                }
                _drag = new PasteDrag(paste.X, paste.Y, paste.Width, paste.Height, (int)tile.X, (int)tile.Y, edge.X, edge.Y);
            }
            else if (_hover || doc.ToolSelection is { ShowShape: true, Drawing.Active: true })
            {
                _pressedTool = doc.ToolSelection.ActiveTool;
                _pressedTool?.Press(doc.WorldEditor, point, tile, modifiers);
            }
            else return;
        }
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    private void UpdatePan(DocumentViewModel doc, PointerPoint point, bool holdPan)
    {
        Vector delta;
        if (point.Properties.IsMiddleButtonPressed)
        {
            if (_pan is not { } last) { _pan = point.Position; return; }
            delta = (last - point.Position) / Zoom;
            _pan = point.Position;
        }
        else
        {
            _pan = null;
            // A held button captures the pointer, so a drag may start or continue in the margin around the world.
            bool dragging = point.Properties.IsLeftButtonPressed || point.Properties.IsRightButtonPressed;
            if (!holdPan || (!_hover && !dragging) || _last is not { } last) return;
            delta = (last.Position - point.Position) / Zoom;
        }
        _center = new Point(Math.Clamp(_center.X + delta.X, 0, doc.World.TilesWide),
            Math.Clamp(_center.Y + delta.Y, 0, doc.World.TilesHigh));
        RequestNextFrameRendering();
    }

    private void MoveActive(DocumentViewModel doc, PointerPoint point, Point tile, KeyModifiers modifiers)
    {
        if (doc.Paste is { } paste)
        {
            if (point.Properties.IsLeftButtonPressed && _drag is { } drag)
                drag.Move(paste, (int)tile.X, (int)tile.Y);
        }
        else if (_hover || _pressedTool != null)
            (_pressedTool ?? doc.ToolSelection.ActiveTool)?.Move(doc.WorldEditor, point, tile, modifiers);
    }

    private void ReleaseTool(DocumentViewModel doc, PointerPoint point, Point tile, KeyModifiers modifiers)
    {
        // Track clamps the cursor for drawing tools. Inspection needs a visible release target.
        if (!_hover && _pressedTool is ArrowTool arrow) arrow.LeaveWindow(doc.WorldEditor, point, tile);
        else _pressedTool?.Release(doc.WorldEditor, point, tile, modifiers);
        _pressedTool = null;
    }

    private void RefreshTracked(DocumentViewModel doc, bool force = false)
    {
        if (_last is not { } point || (!force && !IsPointerOver && _pressedTool == null && _drag == null)) return;
        var tile = Track(point);
        if (_pan == null && TopLevel.GetTopLevel(this) is not Views.MainWindow { IsPanHeld: true } &&
            (_pressedTool != null || _drag != null))
            MoveActive(doc, point, tile, _lastModifiers);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (_document is not { } doc) return;
        var (point, modifiers, holdPan) = ResolvePointer(e);
        _lastModifiers = modifiers;
        // Avalonia dispatches chorded button presses and intermediate releases via PointerMoved.
        UpdatePan(doc, point, holdPan);
        var tile = Track(point);
        bool panning = holdPan || point.Properties.IsMiddleButtonPressed;
        if (!point.Properties.IsLeftButtonPressed && !point.Properties.IsRightButtonPressed)
        {
            if (_pressedTool != null) ReleaseTool(doc, point, tile, modifiers);
            _drag = null;
        }
        if (panning) return;
        MoveActive(doc, point, tile, modifiers);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (_document is not { } doc) return;
        var (point, modifiers, _) = ResolvePointer(e);
        _lastModifiers = modifiers;
        var tile = Track(point);
        if (!point.Properties.IsMiddleButtonPressed) _pan = null;
        bool primary = point.Properties.IsLeftButtonPressed || point.Properties.IsRightButtonPressed;
        if (!primary)
        {
            ReleaseTool(doc, point, tile, modifiers);
            _drag = null;
        }
        if (!primary && !point.Properties.IsMiddleButtonPressed) e.Pointer.Capture(null);
    }

    private void CancelGesture()
    {
        if (_document is { } doc && _last is { } point)
            _pressedTool?.LeaveWindow(doc.WorldEditor, point, doc.CursorTileCoordinate);
        _pressedTool = null;
        _pan = null;
        _drag = null;
        _lastModifiers = KeyModifiers.None;
        _last = null;
        _hover = false;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        // Normal release also raises capture loss. Preserve the pointer for keyboard zoom.
        if (_pressedTool == null && _pan == null && _drag == null) return;
        CancelGesture();
        RequestNextFrameRendering();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        _hover = false;
        // Browsers send the wheel through a second pointer, which never holds the capture of an active drag.
        if (_pressedTool == null && e.Pointer.Captured != this && _document is { } doc)
            doc.ToolSelection.ActiveTool?.LeaveWindow(doc.WorldEditor, e.GetCurrentPoint(this), doc.CursorTileCoordinate);
        RequestNextFrameRendering();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        if (e.Handled || _document == null || e.Delta.Y == 0) return;
        var (point, modifiers, _) = ResolvePointer(e);
        _last = point;
        _lastModifiers = modifiers;
        ZoomAt(Math.Sign(e.Delta.Y), point.Position, e.KeyModifiers.HasFlag(KeyModifiers.Shift), forceTrack: true);
        e.Handled = true;
    }

    private void ZoomAt(int direction, Point? cursor, bool recenter, bool forceTrack = false)
    {
        if (_document is not { } doc || direction == 0) return;
        var middle = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var offset = (cursor ?? middle) - middle;
        var anchor = _center + offset / Zoom;
        SetCameraZoom(doc, Zoom * (direction > 0 ? 2 : .5));
        _center = recenter ? anchor : anchor - offset / Zoom;
        RefreshTracked(doc, forceTrack);
        RequestNextFrameRendering();
    }
}
