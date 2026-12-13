using System;
using System.IO;
using System.Threading;
using System.ComponentModel;
using Avalonia;
using Avalonia.Input;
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
    public SpriteSheetEditorWindow() => InitializeComponent();

    public SpriteSheetEditorWindow(TileProperty tile, int initialStyle = 0) : this()
    {
        _modSheet = ModPreviewKey.ForSheet(tile);
        DataContext = new SpriteSheetEditorViewModel(tile, initialStyle);
        Opened += (_, _) =>
        {
            RevealSelection();
            Model.PropertyChanged += PreviewChanged;
            AppTextures.Changed += RefreshSheet;
            RefreshSheet();
        };
        Closed += (_, _) =>
        {
            Model.PropertyChanged -= PreviewChanged;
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
        var previous = Sheet.Source as Bitmap;
        Sheet.Source = sheet;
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
        ZoomLevel.Text = _zoom.ToString("P0");
        Sheet.Width = TextureHost.Width = bitmap.PixelSize.Width * _zoom;
        Sheet.Height = TextureHost.Height = bitmap.PixelSize.Height * _zoom;
        UpdateHighlight();
    }

    private Rect BoundsOf(EditableFrame frame)
    {
        var position = Model.TexturePosition(frame);
        return new Rect(position.X * _zoom, position.Y * _zoom,
            _zoom * (frame.SizeX * (Model.TextureGridX + Model.FrameGapX) - Model.FrameGapX),
            _zoom * (frame.SizeY * (Model.TextureGridY + Model.FrameGapY) - Model.FrameGapY));
    }

    private void SelectFrame(object? sender, PointerPressedEventArgs e)
    {
        var position = e.GetPosition(Sheet);
        foreach (var frame in Model.Frames)
        {
            if (!BoundsOf(frame).Contains(position)) continue;
            Model.SelectedFrame = frame;
            RevealSelection();
            break;
        }
    }

    private void PreviewChanged(object? sender, PropertyChangedEventArgs e) => UpdateHighlight();

    private void UpdateHighlight()
    {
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
        Model.Reset();
        RevealSelection();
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
