using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.OpenGL;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.VisualTree;
using Microsoft.Xna.Framework.Graphics;
using SkiaSharp;
using TEdit5.Services;

namespace TEdit5.Controls.WorldRenderEngine;

// Browser counterpart of the desktop GL surface, with the same name and members so the shared
// DesktopGlWorldRenderBox compiles against it. Avalonia lends its Skia context during rendering.
// Frames go to a retained surface, so menus and tooltips over the map do not redraw the world.
public abstract class DesktopGlSurface : Control
{
    private GraphicsDevice? _device;
    private SKSurface? _frame;
    private GRContext? _context;
    private PixelSize _size;
    private bool _dirty = true, _drawErrorReported;
    protected double Scale => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;

    internal static PixelSize FramebufferSize(Size bounds, double scale) =>
        new(Math.Max(1, (int)(bounds.Width * scale)), Math.Max(1, (int)(bounds.Height * scale)));

    protected abstract void Load(GraphicsDevice device);
    protected abstract void Draw(GraphicsDevice device, GlInterface gl);
    protected abstract void Unload();

    protected void RequestNextFrameRendering()
    {
        _dirty = true;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));
        if (Bounds.Width >= 1 && Bounds.Height >= 1)
            context.Custom(new FrameOperation(this, new Rect(Bounds.Size), Scale));
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Release();
    }

    // The compositor runs on the UI thread in single-threaded WebAssembly, so document state is stable here.
    private void RenderFrame(SKCanvas canvas, GRContext? context, double scale)
    {
        if (!this.IsAttachedToVisualTree()) return;
        var size = FramebufferSize(Bounds.Size, scale);
        // A lost WebGL context arrives as a new one. Every GPU object belongs to the old context.
        if (_device != null && context != _context) Release();
        if (_device == null)
        {
            _context = context;
            _device = new GraphicsDevice();
            Load(_device);
            _dirty = true;
            DesktopDiagnostics.Info("renderer.ready", context == null ? "backend=skia-software" : "backend=skia-webgl");
        }
        if (_frame == null || _size != size)
        {
            _frame?.Dispose();
            var info = Texture2D.Info(size.Width, size.Height);
            _frame = (context == null ? null : SKSurface.Create(context, false, info)) ?? SKSurface.Create(info);
            _size = size;
            _dirty = true;
        }
        if (_dirty)
        {
            _dirty = false;
            _device.BeginFrame(_frame.Canvas, context, size.Width, size.Height);
            try { Draw(_device, null!); }
            finally { _device.EndFrame(); }
        }
        canvas.Save();
        canvas.Scale((float)(1 / scale));
        _frame.Draw(canvas, 0, 0, null);
        canvas.Restore();
    }

    private void Release()
    {
        try { Unload(); }
        finally
        {
            _frame?.Dispose();
            _frame = null;
            _device?.Dispose();
            _device = null;
            _context = null;
            _drawErrorReported = false;
        }
    }

    private sealed class FrameOperation(DesktopGlSurface owner, Rect bounds, double scale) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;
        public bool HitTest(Point p) => bounds.Contains(p);
        // Each invalidation must reach RenderFrame even when the bounds are unchanged.
        public bool Equals(ICustomDrawOperation? other) => false;
        public void Dispose() { }

        public void Render(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } feature) return;
            using var lease = feature.Lease();
            try { owner.RenderFrame(lease.SkCanvas, lease.GrContext, scale); }
            catch (Exception error)
            {
                // One bad frame must not stop Avalonia's render loop and take the whole page with it.
                if (owner._drawErrorReported) return;
                owner._drawErrorReported = true;
                DesktopDiagnostics.Warn("renderer.draw.failed", error);
                Console.Error.WriteLine(error);
            }
        }
    }
}
