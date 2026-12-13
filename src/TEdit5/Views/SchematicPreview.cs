using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.VisualTree;
using TEdit.Editor.Clipboard;
using TEdit.Render;
using Color = Microsoft.Xna.Framework.Color;

namespace TEdit5.Views;

// Each realized row owns a single thumbnail. No world-sized bitmap or
// persistent collection of thumbnails is allocated for a clipboard list.
internal sealed class SchematicPreview : Image
{
    private const int MaxSide = 256;
    private static readonly SemaphoreSlim Workers = new(2);
    private CancellationTokenSource? _pending;

    internal SchematicPreview()
    {
        Stretch = Stretch.Uniform;
        Height = 84;
        IsHitTestVisible = false;
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Refresh();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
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
        _pending?.Cancel();
        _pending = null;
        var old = Source as Bitmap;
        Source = null;
        old?.Dispose();
    }

    private async void Refresh()
    {
        Clear();
        if (DataContext is not ClipboardBuffer item || item.Size.X < 1 || item.Size.Y < 1) return;
        using var request = _pending = new CancellationTokenSource();
        try
        {
            await Workers.WaitAsync(request.Token);
            try
            {
                var result = await Task.Run(() => Sample(item, request.Token), request.Token);
                if (request == _pending) Source = CreateBitmap(result.Size, result.Pixels);
            }
            finally { Workers.Release(); }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception e) { Trace.TraceWarning(e.Message); }
        finally { if (request == _pending) _pending = null; }
    }

    internal static (PixelSize Size, Color[] Pixels) Sample(ClipboardBuffer buffer, CancellationToken token)
    {
        double scale = Math.Max(1, Math.Max(buffer.Size.X, buffer.Size.Y) / (double)MaxSide);
        var size = new PixelSize(Math.Max(1, (int)(buffer.Size.X / scale)), Math.Max(1, (int)(buffer.Size.Y / scale)));
        var pixels = new Color[size.Width * size.Height];
        for (int x = 0; x < size.Width; x++)
        {
            token.ThrowIfCancellationRequested();
            int sourceX = (int)(x * scale);
            for (int y = 0; y < size.Height; y++)
                pixels[y * size.Width + x] = PixelMap.GetTileColor(buffer.Tiles[sourceX, (int)(y * scale)], Color.Transparent);
        }
        return (size, pixels);
    }

    private static unsafe Bitmap CreateBitmap(PixelSize size, Color[] pixels)
    {
        fixed (Color* data = pixels)
            return new Bitmap(PixelFormat.Rgba8888, AlphaFormat.Unpremul, (IntPtr)data, size, new Vector(96, 96), size.Width * 4);
    }
}
