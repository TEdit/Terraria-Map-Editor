using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.ComponentModel;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using TEdit.Properties;
using TEdit.Terraria.Objects;
using TEdit.ViewModel;
using TEdit5.ViewModels.Inspect;
using TEdit5.Services;

namespace TEdit5.Views.Inspect;

public partial class SpriteSheetEditorWindow : Window
{
    public SpriteSheetEditorWindow()
    {
        InitializeComponent();
        _grid = new FrameGrid(this) { IsHitTestVisible = false, IsVisible = false };
        TextureHost.Children.Insert(1, _grid);
    }

    public SpriteSheetEditorWindow(TileProperty tile, int initialStyle = 0)
        : this(tile, new SpriteSheetEditorViewModel(tile, initialStyle)) { }

    internal SpriteSheetEditorWindow(TileProperty tile, SpriteSheetEditorViewModel editor) : this()
    {
        _modSheet = ModPreviewKey.ForSheet(tile);
        DataContext = editor;
        SheetViewport.AddHandler(PointerWheelChangedEvent, WheelZoom, RoutingStrategies.Tunnel);
        Opened += (_, _) =>
        {
            RevealSelection();
            Model.PropertyChanged += PreviewChanged;
            Model.Frames.CollectionChanged += FramesChanged;
            AppTextures.Changed += RefreshSheet;
            RefreshSheet();
        };
        Closed += (_, _) =>
        {
            Model.PropertyChanged -= PreviewChanged;
            Model.Frames.CollectionChanged -= FramesChanged;
            AppTextures.Changed -= RefreshSheet;
            _pending?.Cancel();
            _pending = null;
            if (_tracked != null) _tracked.PropertyChanged -= PreviewChanged;
            var bitmap = Sheet.Source as Bitmap;
            Sheet.Source = null;
            bitmap?.Dispose();
        };
    }

    private SpriteSheetEditorViewModel Model => (SpriteSheetEditorViewModel)DataContext!;
    private EditableFrame? _tracked;
    private double _zoom;

    private readonly FrameGrid _grid;
    private readonly ModPreviewKey? _modSheet;
    private CancellationTokenSource? _pending;

    private async void RefreshSheet()
    {
        if (_modSheet is not { } mod)
        {
            ShowSheet(SpritePreviews.IsAvailable ? SpritePreviews.Load(Model.TileId) : null);
            return;
        }

        _pending?.Cancel();
        ShowSheet(null);
        using var request = new CancellationTokenSource();
        _pending = request;
        try
        {
            var sheet = await SpritePreviews.LoadModAsync(mod.ModName, mod.Category, mod.Name, request.Token);
            if (_pending == request) ShowSheet(sheet);
            else sheet?.Dispose();
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        finally
        {
            if (_pending == request) _pending = null;
        }
    }

    private void ShowSheet(Bitmap? sheet)
    {
        ClearRegion();
        var previous = Sheet.Source as Bitmap;
        Sheet.Source = sheet;
        _grid.IsVisible = sheet != null;
        previous?.Dispose();
        ZoomActions.IsEnabled = GridActions.IsEnabled = sheet != null;
        NoTexture.IsVisible = sheet == null;
        if (sheet != null) Zoom(_zoom == 0 ? 2 : _zoom);
        else Highlight.IsVisible = false;
    }

    private void ZoomIn(object? sender, RoutedEventArgs e) => Zoom(_zoom * 2);
    private void ZoomOut(object? sender, RoutedEventArgs e) => Zoom(_zoom / 2);

    private void Zoom(double scale)
    {
        if (Sheet.Source is not Bitmap bitmap) return;
        _zoom = Math.Clamp(scale, .25, 16);
        ZoomLevel.Text = _zoom.ToString("0.0×");
        _grid.Width = Sheet.Width = TextureHost.Width = bitmap.PixelSize.Width * _zoom;
        _grid.Height = Sheet.Height = TextureHost.Height = bitmap.PixelSize.Height * _zoom;
        UpdateHighlight();
        PositionRegion();
    }

    private void WheelZoom(object? sender, PointerWheelEventArgs e)
    {
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Control) || Sheet.Source == null || e.Delta.Y == 0) return;
        Zoom(e.Delta.Y > 0 ? _zoom * 1.5 : _zoom / 1.5);
        e.Handled = true;
    }

    private Rect BoundsOf(EditableFrame frame)
    {
        var bounds = Model.BoundsOf(frame);
        return new Rect(bounds.X * _zoom, bounds.Y * _zoom, bounds.Width * _zoom, bounds.Height * _zoom);
    }

    private void FramesChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs args) =>
        _grid.InvalidateVisual();

    // A single editor overlay keeps a large sheet from creating a control per cell.
    private sealed class FrameGrid(SpriteSheetEditorWindow owner) : Control
    {
        private static readonly Pen Cell = new(SolidColorBrush.Parse("#5AC8C8C8"), 1);
        private static readonly Pen Gap = new(SolidColorBrush.Parse("#3CFF8C32"), 1);
        private static readonly Pen Frame = new(Brushes.Red, 1);
        private static readonly IBrush FrameFill = SolidColorBrush.Parse("#14FF0000");

        public override void Render(DrawingContext context)
        {
            var model = owner.Model;
            var zoom = owner._zoom;
            double dx = (model.TextureGridX + model.FrameGapX) * zoom;
            double dy = (model.TextureGridY + model.FrameGapY) * zoom;
            if (dx >= 4)
                for (double x = 0; x < Bounds.Width; x += dx)
                {
                    context.DrawLine(Cell, new(x, 0), new(x, Bounds.Height));
                    var gap = x + model.TextureGridX * zoom;
                    if (model.FrameGapX > 0 && gap < Bounds.Width)
                        context.DrawLine(Gap, new(gap, 0), new(gap, Bounds.Height));
                }
            if (dy >= 4)
                for (double y = 0; y < Bounds.Height; y += dy)
                {
                    context.DrawLine(Cell, new(0, y), new(Bounds.Width, y));
                    var gap = y + model.TextureGridY * zoom;
                    if (model.FrameGapY > 0 && gap < Bounds.Height)
                        context.DrawLine(Gap, new(0, gap), new(Bounds.Width, gap));
                }
            foreach (var frame in model.Frames)
                if (frame != model.SelectedFrame)
                    context.DrawRectangle(FrameFill, Frame, owner.BoundsOf(frame));
        }
    }

    private Point? _start;
    private EditableFrame? _region;

    private void ClearRegion()
    {
        _region = null;
        _start = null;
        Region.IsVisible = AddSelectionButton.IsVisible = false;
    }

    private void BeginSelection(object? sender, PointerPressedEventArgs e)
    {
        if (Sheet.Source == null || !e.GetCurrentPoint(Sheet).Properties.IsLeftButtonPressed) return;
        ClearRegion();
        _start = e.GetPosition(Sheet);
        e.Pointer.Capture(Sheet);
        e.Handled = true;
    }

    private void MoveSelection(object? sender, PointerEventArgs e)
    {
        if (Sheet.Source is not Bitmap sheet || _zoom <= 0) return;
        var point = e.GetPosition(Sheet);
        int x = (int)(point.X / _zoom), y = (int)(point.Y / _zoom);
        int dx = Model.TextureGridX + Model.FrameGapX, dy = Model.TextureGridY + Model.FrameGapY;
        if (dx < 1 || dy < 1) return;
        MouseCoords.Text = string.Format(Language.sprite_coords_format, x, y, x / dx, y / dy);
        if (_start is not { } start) return;
        _region = Math.Abs(point.X - start.X) < 3 * _zoom && Math.Abs(point.Y - start.Y) < 3 * _zoom ? null :
            Model.Selection((int)(start.X / _zoom), (int)(start.Y / _zoom), x, y, sheet.PixelSize.Width, sheet.PixelSize.Height);
        PositionRegion();
    }

    private void PositionRegion()
    {
        Region.IsVisible = _region != null;
        if (_region == null) return;
        Canvas.SetLeft(Region, _region.PixelX * _zoom);
        Canvas.SetTop(Region, _region.PixelY * _zoom);
        Region.Width = _region.PixelWidth * _zoom;
        Region.Height = _region.PixelHeight * _zoom;
    }

    private void EndSelection(object? sender, PointerReleasedEventArgs e)
    {
        if (_start == null) return;
        MoveSelection(sender, e);
        _start = null;
        e.Pointer.Capture(null);
        AddSelectionButton.IsVisible = _region != null;
        if (_region == null)
        {
            var point = e.GetPosition(Sheet);
            Model.SelectedFrame = Model.Frames.FirstOrDefault(frame => BoundsOf(frame).Contains(point));
            RevealSelection();
        }
        e.Handled = true;
    }

    private void CaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (_start != null) ClearRegion();
    }

    private void LeaveSheet(object? sender, PointerEventArgs e) => MouseCoords.Text = "";

    private void AddSelection(object? sender, RoutedEventArgs e)
    {
        if (_region == null) return;
        Model.Frames.Add(_region);
        Model.SelectedFrame = _region;
        ClearRegion();
        RevealSelection();
        FrameName.Focus();
        FrameName.SelectAll();
    }

    private void PreviewChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Model.FrameGapX) or nameof(Model.FrameGapY)
            or nameof(Model.TextureGridX) or nameof(Model.TextureGridY)) ClearRegion();
        UpdateHighlight();
    }

    private void UpdateHighlight()
    {
        _grid.InvalidateVisual();
        if (Model.SelectedFrame != _tracked)
        {
            if (_tracked != null) _tracked.PropertyChanged -= PreviewChanged;
            _tracked = Model.SelectedFrame;
            if (_tracked != null) _tracked.PropertyChanged += PreviewChanged;
        }
        Highlight.IsVisible = _tracked != null && Sheet.Source != null;
        if (_tracked == null || Sheet.Source == null) return;
        var rect = BoundsOf(_tracked);
        Canvas.SetLeft(Highlight, rect.X);
        Canvas.SetTop(Highlight, rect.Y);
        Highlight.Width = Math.Max(0, rect.Width);
        Highlight.Height = Math.Max(0, rect.Height);
        Highlight.BringIntoView();
    }

    private void RevealSelection()
    {
        if (Model.SelectedFrame is { } selected) FrameList.ScrollIntoView(selected);
    }

    private unsafe void Regenerate(object? sender, RoutedEventArgs e)
    {
        if (Sheet.Source is not Bitmap bitmap) return;
        var size = bitmap.PixelSize;
        try
        {
            byte[]? pixels = null;
            if (sender == Detect)
            {
                pixels = new byte[size.Width * size.Height * 4];
                fixed (byte* data = pixels)
                    bitmap.CopyPixels(new PixelRect(size), (IntPtr)data, pixels.Length, size.Width * 4);
                if (bitmap.Format == Avalonia.Platform.PixelFormat.Bgra8888)
                    for (int i = 0; i < pixels.Length; i += 4)
                        (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
            }
            Model.Regenerate(size.Width, size.Height, pixels, single: sender == SingleFrame);
            ClearRegion();
            RevealSelection();
        }
        catch (Exception error) when (error is InvalidDataException or NotSupportedException)
        {
            Model.Status = error.Message;
        }
    }

    private void AddFrame(object? sender, RoutedEventArgs e)
    {
        Model.Add();
        RevealSelection();
        FrameName.Focus();
        FrameName.SelectAll();
    }

    private void RemoveFrame(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: EditableFrame frame }) Model.Remove(frame);
    }

    private void Reset(object? sender, RoutedEventArgs e)
    {
        try
        {
            Model.Reset();
            ClearRegion();
            RevealSelection();
        }
        catch (Exception ex) { Model.Status = $"{Language.common_error} · {ex.Message}"; }
    }

    private void Save(object? sender, RoutedEventArgs e)
    {
        try { Model.Save(); }
        catch (Exception ex) { Model.Status = $"{Language.common_error} · {ex.Message}"; }
    }

    private async void SaveCopy(object? sender, RoutedEventArgs e)
    {
        try
        {
            using var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = Language.menu_file_saveas,
                SuggestedFileName = $"{Model.TileId}.json",
                DefaultExtension = "json",
                FileTypeChoices = [new(Language.spriteeditor_frames) { Patterns = ["*.json"] }]
            });
            if (file == null) return;
            if (file.TryGetLocalPath() is not { } path) throw new IOException(Language.common_error);
            await Model.ExportAsync(path);
            Model.Status = file.Name;
        }
        catch (Exception ex)
        {
            Model.Status = $"{Language.common_error} · {ex.Message}";
        }
    }

    private void CloseEditor(object? sender, RoutedEventArgs e) => Close();
}
