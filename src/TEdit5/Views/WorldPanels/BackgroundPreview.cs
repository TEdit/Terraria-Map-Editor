using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.VisualTree;
using TEdit.Terraria;
using TEdit.Terraria.DataModel;
using TEdit5.Services;
using TEdit5.ViewModels.WorldPanels;

namespace TEdit5.Views.WorldPanels;

/// <summary>Installed content thumbnails. The UI stacks cropped first frames from far to near.</summary>
public sealed class BackgroundPreview : Viewbox
{
    // Decode a single sheet at a time even when opening a long drop-down.
    private static readonly SemaphoreSlim Decoder = new(1);
    private CancellationTokenSource? _request;
    public bool IsTree { get; set; }

    public BackgroundPreview()
    {
        IsHitTestVisible = false;
        StretchDirection = StretchDirection.DownOnly;
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        AppTextures.Changed += Refresh;
        Refresh();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        AppTextures.Changed -= Refresh;
        Clear();
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (this.IsAttachedToVisualTree()) Refresh();
    }

    private void Clear()
    {
        _request?.Cancel();
        _request = null;
        if (Child is not Canvas layers) return;
        Child = null;
        foreach (Image image in layers.Children) (image.Source as Bitmap)?.Dispose();
    }

    private async void Refresh()
    {
        Clear();
        if (!AppTextures.IsAvailable || DataContext is not WorldChoice choice ||
            (IsTree ? choice.TreeTop < 0 : choice.Background == null)) return;

        using var request = _request = new CancellationTokenSource();
        var tree = IsTree;
        try
        {
            await Decoder.WaitAsync(request.Token);
            try
            {
                foreach (var index in tree ? [choice.TreeTop] : Layers(choice.Background!, choice.Underworld))
                {
                    request.Token.ThrowIfCancellationRequested();
                    var frame = await Task.Run(() => Load(index, tree, choice.Underworld), request.Token);
                    if (frame == null) continue;
                    if (_request != request)
                    {
                        frame.Dispose();
                        return;
                    }
                    // WPF scales each layer to the first frame's width and aligns its base.
                    var canvas = Child as Canvas ?? new Canvas
                    {
                        Width = frame.PixelSize.Width, Height = frame.PixelSize.Height, ClipToBounds = true
                    };
                    var image = new Image { Source = frame, Width = canvas.Width };
                    Canvas.SetBottom(image, 0);
                    canvas.Children.Add(image);
                    if (Child == null) Child = canvas;
                }
            }
            finally { Decoder.Release(); }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex) { Trace.TraceWarning(ex.ToString()); }
        finally
        {
            if (_request == request) _request = null;
        }
    }

    internal static IEnumerable<int> Layers(BackgroundStyle style, bool underworld)
    {
        var primary = style.Textures ?? [];
        var secondary = style.SecondaryTextures ?? [];
        var layers = primary.Take(1);
        if (!underworld)
            layers = layers.Concat(secondary.Take(2)).Concat(primary.Skip(1).Take(2));
        return layers.Where(index => index >= 0);
    }

    private static unsafe Bitmap? Load(int index, bool tree, bool underworld)
    {
        string key = tree ? $"Tree_Tops_{index}" : underworld
            ? Path.Combine("Backgrounds", $"Underworld {index}") : $"Background_{index}";
        using var sheet = AppTextures.Open(key);
        if (sheet == null) return null;

        int width = sheet.Width, height = sheet.Height;
        if (tree)
        {
            var (w, h) = index switch
            {
                2 or 11 or 13 => (114, 96),
                3 => (80, 140),
                >= 22 and <= 28 or 31 => (116, 96),
                29 or 30 => (118, 96),
                _ => (80, 80)
            };
            width = Math.Min(width, w);
            height = Math.Min(height, h);
        }
        else if (WorldConfiguration.BackgroundStyles.SpriteSheetById.TryGetValue(index, out var grid))
        {
            width /= Math.Max(1, grid.Columns);
            height /= Math.Max(1, grid.Rows);
        }
        if (width < 1 || height < 1) return null;

        // Retain only a miniature first frame, releasing the pooled source sheet immediately.
        double scale = Math.Min(1, 128d / Math.Max(width, height));
        var size = new PixelSize(Math.Max(1, (int)(width * scale)), Math.Max(1, (int)(height * scale)));
        var pixels = new byte[size.Width * size.Height * 4];
        for (int y = 0; y < size.Height; y++)
        {
            int offset = (y * height / size.Height) * sheet.Width;
            for (int x = 0; x < size.Width; x++)
                Buffer.BlockCopy(sheet.Pixels, (offset + x * width / size.Width) * 4, pixels,
                    (y * size.Width + x) * 4, 4);
        }

        fixed (byte* data = pixels)
            return new Bitmap(PixelFormat.Rgba8888, AlphaFormat.Premul, (IntPtr)data,
                size, new Vector(96, 96), size.Width * 4);
    }
}
