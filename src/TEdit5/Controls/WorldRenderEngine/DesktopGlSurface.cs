using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Wayland;
using Microsoft.Xna.Framework.Graphics;
using TEdit.Properties;
using TEdit5.Services;

namespace TEdit5.Controls.WorldRenderEngine;

// Avalonia owns the context and swaps. MonoGame owns the sprite resources.
public abstract class DesktopGlSurface : OpenGlControlBase
{
    internal static bool RequireCoreProfile { get; set; }
    private DesktopGlContext? _context;
    private GraphicsDevice? _device;
    private bool _drawErrorReported;
    protected double Scale => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;

    // Match OpenGlControlBase.GetPixelSize in Avalonia 12.2.1. PixelSize.FromSize
    // rounds up and can make the viewport one pixel larger than the actual FBO.
    internal static PixelSize FramebufferSize(Size bounds, double scale) =>
        new(Math.Max(1, (int)(bounds.Width * scale)), Math.Max(1, (int)(bounds.Height * scale)));

    internal static int StartDesktop(AppBuilder builder, bool wayland, string[] args)
    {
        bool initialized = false;
        try
        {
            return Configure(builder, wayland).AfterSetup(_ => initialized = true)
                .StartWithClassicDesktopLifetime(args);
        }
        catch (AvaloniaWaylandException ex) when (wayland && !initialized)
        {
            DesktopDiagnostics.Warn("renderer.wayland.failed", ex);
            // A forced Wayland launch must remain distinguishable from a successful X11 run.
            Console.Error.WriteLine(Language.ResourceManager.GetString("renderer_wayland_start_failed", Language.Culture));
            Console.Error.WriteLine(ex.Message);
            return 3;
        }
    }

    private static AppBuilder Configure(AppBuilder builder, bool wayland)
    {
        GlVersion[] profiles = RequireCoreProfile
            ? [new(GlProfileType.OpenGL, 3, 3, false)]
            : [new(GlProfileType.OpenGL, 3, 3, true), new(GlProfileType.OpenGL, 2, 1)];
        if (OperatingSystem.IsWindows())
            return builder.With(new Win32PlatformOptions
            {
                RenderingMode = [Win32RenderingMode.Wgl],
                WglProfiles = profiles,
                // Keep ServerCompositor and SwapBuffers on the UI thread (HWND owner) to avoid
                // cross-thread WGL presentation stalls on the UI-thread-owned window.
                ShouldRenderOnUIThread = true
            });
        if (OperatingSystem.IsMacOS())
            return builder.With(new AvaloniaNativePlatformOptions { RenderingMode = [AvaloniaNativeRenderingMode.OpenGl] });
        if (wayland)
            return builder.UseWayland().With(new WaylandPlatformOptions { GlProfiles = profiles });
        return builder.With(new X11PlatformOptions
        {
            RenderingMode = [X11RenderingMode.Glx, X11RenderingMode.Egl], GlProfiles = profiles
        });
    }

    public override void Render(DrawingContext context) =>
        context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));

    protected override void OnOpenGlInit(GlInterface gl)
    {
        _drawErrorReported = false;
        try
        {
            Console.WriteLine($"Avalonia DesktopGL: {gl.Version}, {gl.GetString(0x1F01)}");
            if (GlVersion.Type != GlProfileType.OpenGL)
                throw new NotSupportedException("MonoGame DesktopGL needs desktop OpenGL.");
            if (RequireCoreProfile)
            {
                gl.GetIntegerv(0x9126, out int mask); // GL_CONTEXT_PROFILE_MASK
                if ((mask & 1) == 0) throw new NotSupportedException("Expected core OpenGL.");
            }
            _context = new DesktopGlContext(gl);
            var size = FramebufferSize(Bounds.Size, Scale);
            _device = new GraphicsDevice(GraphicsAdapter.DefaultAdapter, GraphicsProfile.HiDef,
                new PresentationParameters
                {
                    BackBufferWidth = size.Width, BackBufferHeight = size.Height,
                    // Avoid clearing FBO 0 before Avalonia supplies the real surface.
                    RenderTargetUsage = RenderTargetUsage.PreserveContents,
                    DepthStencilFormat = DepthFormat.None,
                    PresentationInterval = PresentInterval.Immediate
                });
            Load(_device);
            DesktopDiagnostics.Info("renderer.ready", $"backend=desktopgl version={GlVersion.Major}.{GlVersion.Minor}");
        }
        catch (Exception error)
        {
            DesktopDiagnostics.Warn("renderer.init.failed", error);
            if (_context != null) Release(true);
            throw;
        }
    }

    protected abstract void Load(GraphicsDevice device);
    protected abstract void Draw(GraphicsDevice device, GlInterface gl);
    protected abstract void Unload();

    protected override void OnOpenGlRender(GlInterface gl, int fb)
    {
        try { RenderFrame(gl, fb); }
        catch (Exception error)
        {
            if (!_drawErrorReported) DesktopDiagnostics.Warn("renderer.draw.failed", error);
            _drawErrorReported = true;
            throw;
        }
    }

    private void RenderFrame(GlInterface gl, int fb)
    {
        _context!.BeginFrame();
        var device = _device!;
        var size = FramebufferSize(Bounds.Size, Scale);
        DesktopGlContext.DefaultFramebuffer(device) = fb;
        gl.BindFramebuffer(0x8D40, fb);
        var pp = device.PresentationParameters;
        if (pp.BackBufferWidth != size.Width || pp.BackBufferHeight != size.Height)
        {
            pp.BackBufferWidth = size.Width;
            pp.BackBufferHeight = size.Height;
            device.ScissorRectangle = new Microsoft.Xna.Framework.Rectangle(0, 0, size.Width, size.Height);
        }
        device.Viewport = new Viewport(0, 0, size.Width, size.Height);
        Draw(device, gl);
        _context.CheckDraw();
        device.Present();
        int error = gl.GetError();
        if (error != 0) throw new InvalidOperationException($"DesktopGL draw failed with GL error 0x{error:X}.");
    }

    protected override void OnOpenGlDeinit(GlInterface gl) => Release(true);
    protected override void OnOpenGlLost()
    {
        DesktopDiagnostics.Warn("renderer.context.lost");
        Release(false);
    }

    private void Release(bool current)
    {
        try
        {
            Unload();
            if (current && _device != null)
            {
                // Drain MonoGame's deferred texture retirement before giving back the context.
                _device.Present();
                _device.Present();
            }
        }
        finally
        {
            try { _device?.Dispose(); }
            finally
            {
                _device = null;
                _context?.Release(current);
                _context = null;
            }
        }
    }
}
