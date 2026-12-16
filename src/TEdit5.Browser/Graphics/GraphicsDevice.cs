using System;
using System.IO;
using System.Runtime.InteropServices;
using SkiaSharp;

// The browser build keeps MonoGame's value types (Color, Rectangle, Matrix, blend states) and replaces
// only the classes that own GPU state. Types declared in source win over the referenced MonoGame
// assembly, so the shared renderer binds to these without changes.
namespace Microsoft.Xna.Framework.Graphics;

public sealed class GraphicsDevice : IDisposable
{
    private RenderTarget2D? _target;
    private SKCanvas? _screen;

    internal GRContext? Context { get; private set; }
    internal SKCanvas Canvas => _target?.Canvas ?? _screen
        ?? throw new InvalidOperationException("No frame is being drawn.");
    public Viewport Viewport { get; private set; }
    public DeviceMetrics Metrics { get; } = new();
    private Viewport _screenViewport;

    public sealed class DeviceMetrics
    {
        public long SpriteCount { get; internal set; }
        public long DrawCount { get; internal set; }
    }

    internal void BeginFrame(SKCanvas canvas, GRContext? context, int width, int height)
    {
        _screen = canvas;
        _target = null;
        Context = context;
        Viewport = _screenViewport = new Viewport(0, 0, width, height);
    }

    internal void EndFrame()
    {
        _target = null;
        _screen = null;
    }

    public void SetRenderTarget(RenderTarget2D? target)
    {
        _target = target;
        Viewport = target == null ? _screenViewport : new Viewport(0, 0, target.Width, target.Height);
    }

    public void Clear(Color color) => Canvas.Clear(new SKColor(color.R, color.G, color.B, color.A));

    public void Dispose() => EndFrame();
}

public class Texture2D : IDisposable
{
    private SKImage? _image;
    private SKShader? _shader;
    protected readonly GraphicsDevice Device;
    public int Width { get; }
    public int Height { get; }
    public Rectangle Bounds => new(0, 0, Width, Height);
    public bool IsDisposed { get; private set; }

    // XNA pixels are premultiplied RGBA, which is also Skia's native layout here.
    internal static SKImageInfo Info(int width, int height) =>
        new(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);

    public Texture2D(GraphicsDevice device, int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        Device = device;
        Width = width;
        Height = height;
    }

    internal virtual SKImage Image => _image ?? throw new InvalidOperationException("The texture has no data.");
    // Skia uploads the image on first use and evicts it under memory pressure.
    internal virtual SKShader Shader =>
        _shader ??= Image.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, new SKSamplingOptions(SKFilterMode.Nearest));

    public void SetData<T>(T[] data) where T : unmanaged => SetData(data, 0, data.Length);

    public void SetData<T>(T[] data, int start, int count) where T : unmanaged
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        var bytes = MemoryMarshal.AsBytes(data.AsSpan(start, count));
        int size = Width * Height * 4;
        if (bytes.Length < size) throw new ArgumentException("Not enough pixels.", nameof(count));
        Release();
        _image = SKImage.FromPixelCopy(Info(Width, Height), bytes[..size]);
    }

    public static Texture2D FromStream(GraphicsDevice device, Stream stream)
    {
        using var decoded = SKBitmap.Decode(stream) ?? throw new InvalidDataException("Unreadable image.");
        // MonoGame leaves decoded PNG colors unpremultiplied. Keep that, so overlay tints match the desktop.
        using var straight = new SKBitmap(new SKImageInfo(decoded.Width, decoded.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        if (!decoded.PeekPixels().ReadPixels(straight.Info, straight.GetPixels(), straight.RowBytes, 0, 0))
            throw new InvalidDataException("Unreadable image.");
        var texture = new Texture2D(device, decoded.Width, decoded.Height);
        var pixels = MemoryMarshal.Cast<byte, Color>(straight.GetPixelSpan()).ToArray();
        // MonoGame's default color processor also clears fully transparent pixels.
        foreach (ref var pixel in pixels.AsSpan())
            if (pixel.A == 0) pixel = Color.Transparent;
        texture.SetData(pixels);
        return texture;
    }

    private void Release()
    {
        _shader?.Dispose();
        _shader = null;
        _image?.Dispose();
        _image = null;
    }

    protected virtual void Dispose(bool disposing) => Release();

    public void Dispose()
    {
        if (IsDisposed) return;
        IsDisposed = true;
        Dispose(true);
    }
}

public sealed class RenderTarget2D : Texture2D
{
    private readonly SKSurface _surface;
    private SKImage? _snapshot;
    private SKShader? _snapshotShader;

    public RenderTarget2D(GraphicsDevice device, int width, int height) : base(device, width, height)
    {
        _surface = (device.Context is { } context ? SKSurface.Create(context, false, Info(width, height)) : null)
            ?? SKSurface.Create(Info(width, height))
            ?? throw new InvalidOperationException("Cannot create a render target.");
    }

    public RenderTarget2D(GraphicsDevice device, int width, int height, bool mipMap, SurfaceFormat format,
        DepthFormat depth, int samples, RenderTargetUsage usage) : this(device, width, height) { }

    // Any new drawing makes the previous snapshot stale.
    internal SKCanvas Canvas
    {
        get
        {
            ReleaseSnapshot();
            return _surface.Canvas;
        }
    }

    internal override SKImage Image => _snapshot ??= _surface.Snapshot();
    internal override SKShader Shader => _snapshotShader ??= Image.ToShader(SKShaderTileMode.Clamp,
        SKShaderTileMode.Clamp, new SKSamplingOptions(SKFilterMode.Nearest));

    public unsafe void GetData(Color[] pixels)
    {
        if (pixels.Length < Width * Height) throw new ArgumentException("Not enough space.", nameof(pixels));
        fixed (Color* destination = pixels)
            if (!_surface.ReadPixels(Info(Width, Height), (nint)destination, Width * 4, 0, 0))
                throw new InvalidOperationException("Cannot read the render target.");
    }

    private void ReleaseSnapshot()
    {
        _snapshotShader?.Dispose();
        _snapshotShader = null;
        _snapshot?.Dispose();
        _snapshot = null;
    }

    protected override void Dispose(bool disposing)
    {
        ReleaseSnapshot();
        _surface.Dispose();
    }
}
