using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;
using System;
using System.Runtime.InteropServices;
using TEdit.Common;
using TEdit.Terraria;

namespace TEdit5.Controls.WorldRenderEngine.Layers;

public class MinimapPixelsCustomDrawOp(Rect bounds, World world, bool showBackground,
    TEdit.Render.PixelMap.Palette? palette = null) : ICustomDrawOperation
{
    private SKImage? _image;
    public Rect Bounds { get; } = bounds;
    public bool HitTest(Point p) => false;
    public bool Equals(ICustomDrawOperation? other) => false;
    public void Dispose() => _image?.Dispose();

    public void Render(ImmediateDrawingContext context)
    {
        if (world.TilesWide <= 0 || world.TilesHigh <= 0) return;
        var leaseFeature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
        if (leaseFeature == null) return;

        using var lease = leaseFeature.Lease();
        // Avalonia can replay this operation for unrelated viewport frames.
        _image ??= CreateImage();
        var destination = SKRect.Create((float)Bounds.Width, (float)Bounds.Height);
        lease.SkCanvas.DrawImage(_image, destination, new SKSamplingOptions(SKFilterMode.Nearest));
    }

    private SKImage CreateImage()
    {
        // Sample using the same full-control coordinates as minimap clicks.
        int width = Math.Clamp((int)Math.Ceiling(Bounds.Width), 1, world.TilesWide);
        int height = Math.Clamp((int)Math.Ceiling(Bounds.Height), 1, world.TilesHigh);
        using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        var pixels = MemoryMarshal.Cast<byte, SKColor>(bitmap.GetPixelSpan());
        for (int y = 0; y < height; y++)
        {
            int worldY = y * world.TilesHigh / height;
            var background = showBackground ? WorldPixelChunks.Background(world, worldY) : TEditColor.Black;
            for (int x = 0; x < width; x++)
            {
                int worldX = x * world.TilesWide / width;
                var tile = world.Tiles[worldX, worldY];
                var color = WorldPixelChunks.TileColor(tile, background, palette: palette);
                pixels[y * width + x] = new SKColor(color.R, color.G, color.B);
            }
        }

        bitmap.SetImmutable();
        return SKImage.FromBitmap(bitmap);
    }
}
