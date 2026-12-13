using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.OpenGL;
using TEdit5.Controls.WorldRenderEngine;
using Avalonia.Threading;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Point = Avalonia.Point;

namespace TEdit5.RenderSpike;

internal sealed class DesktopGlViewport(Scene scene, bool split, string? images, bool benchmark) : DesktopGlSurface
{
    private MonoGameScene? _renderer;
    private readonly Measurement? _measurement = benchmark ? new() : null;
    private Camera _camera = scene.Start;
    private Point? _drag;
    private bool _verified;
    protected override void Load(GraphicsDevice device)
    {
        _verified = false;
        _renderer = new MonoGameScene(split, images);
        _renderer.Load(device, scene);
    }

    protected override void Draw(GraphicsDevice device, GlInterface gl)
    {
        var size = device.Viewport;
        if (benchmark && !_verified && size.Width >= 16 && size.Height >= 8)
        {
            VerifyFramebuffer(gl, device);
            _verified = true;
        }
        _renderer!.Draw(device, scene, _camera, _measurement, "Avalonia + DesktopGL");
        if (_measurement == null) return;
        if (_measurement.Done)
        {
            Dispatcher.UIThread.Post(() => (TopLevel.GetTopLevel(this) as Window)?.Close());
            return;
        }
        _camera = scene.Start.Pan(_measurement.Frame, 0);
        RequestNextFrameRendering();
    }

    // Test pixels before warm-up, outside the timing loop. This also exercises the
    // render-target changes used by the WPF renderer for effects and previews.
    private static void VerifyFramebuffer(GlInterface gl, GraphicsDevice device)
    {
        using var target = new RenderTarget2D(device, 4, 4);
        using var batch = new SpriteBatch(device);
        device.SetRenderTarget(target);
        device.Clear(Color.Red);
        device.SetRenderTarget(null);
        device.Clear(Color.Blue);
        batch.Begin();
        batch.Draw(target, Vector2.Zero, Color.White);
        batch.End();
        using var invert = TEdit.View.WorldRenderXna.LoadEffect(device, "InvertEffect.mgfxo");
        batch.Begin(effect: invert);
        batch.Draw(target, new Vector2(8, 0), Color.White);
        batch.End();
        var pixel = System.Runtime.InteropServices.Marshal.AllocHGlobal(4);
        try
        {
            uint Read(int y, int x = 1)
            {
                gl.ReadPixels(x, y, 1, 1, 0x1908, 0x1401, pixel); // RGBA, unsigned byte
                return (uint)System.Runtime.InteropServices.Marshal.ReadInt32(pixel);
            }
            if (Read(device.Viewport.Height - 2) != Color.Red.PackedValue || Read(1) != Color.Blue.PackedValue)
                throw new InvalidOperationException("DesktopGL render target or sprite orientation check failed.");
            if (Read(device.Viewport.Height - 2, 9) != Color.Cyan.PackedValue)
                throw new InvalidOperationException("DesktopGL invert shader check failed.");
            Console.WriteLine("DesktopGL render target, inversion and pixel checks passed.");
        }
        finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(pixel); }
    }

    protected override void Unload()
    {
        _renderer?.Dispose();
        _renderer = null;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (benchmark) return;
        _drag = e.GetPosition(this);
        e.Pointer.Capture(this);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        _drag = null;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) => _drag = null;

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (_drag is not { } last) return;
        var p = e.GetPosition(this);
        _camera = _camera.Pan((float)((last.X - p.X) * Scale), (float)((last.Y - p.Y) * Scale));
        _drag = p;
        RequestNextFrameRendering();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        if (benchmark || e.Delta.Y == 0) return;
        var p = e.GetPosition(this);
        _camera = _camera.ZoomAt((float)(p.X * Scale), (float)(p.Y * Scale), e.Delta.Y > 0);
        RequestNextFrameRendering();
    }
}
