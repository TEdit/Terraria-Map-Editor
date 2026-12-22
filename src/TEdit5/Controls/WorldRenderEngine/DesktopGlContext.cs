using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Avalonia.OpenGL;
using Microsoft.Xna.Framework.Graphics;

namespace TEdit5.Controls.WorldRenderEngine;

// Experimental DesktopGL adapter. The Avalonia GL control owns the context,
// makes it current for callbacks and presents the framebuffer after OnOpenGlRender.
// MonoGame calls these process-wide SDL delegates even for a manually created device.
internal sealed class DesktopGlContext : IDisposable
{
    private static bool _active;
    private bool _disposed;
    private readonly MacSpriteGl? _sprites;
    private readonly List<(FieldInfo Field, object? Original)> _saved = [];
    private readonly Type _sdl = typeof(GraphicsDevice).Assembly.GetType("Sdl+GL", true)!;

    public DesktopGlContext(GlInterface gl)
    {
        if (_active) throw new InvalidOperationException("Only one embedded DesktopGL device can be active.");
        _active = true;
        try
        {
            // The opaque token never leaves these callbacks. SDL must never own or delete it.
            Replace("SDL_GL_CreateContext", (Func<nint, nint>)(_ => 1));
            if (OperatingSystem.IsMacOS() || DesktopGlSurface.RequireCoreProfile)
                _sprites = new MacSpriteGl(gl);
            Replace("GetProcAddress", _sprites is null
                ? (Func<string, nint>)gl.GetProcAddress
                : (Func<string, nint>)_sprites.GetProcAddress);
            Replace("MakeCurrent", (Func<nint, nint, int>)((_, _) => 0));
            Replace("SetSwapInterval", (Func<int, int>)(_ => 0));
            Replace("SwapWindow", (Action<nint>)(_ => { }));
            Replace("DeleteContext", (Action<nint>)(_ => { }));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private void Replace(string name, Delegate callback)
    {
        var field = _sdl.GetField(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new MissingFieldException(_sdl.FullName, name);
        _saved.Add((field, field.GetValue(null)));
        field.SetValue(null, callback.Method.CreateDelegate(field.FieldType, callback.Target));
    }

    // SetRenderTarget(null) must return to Avalonia's FBO, which can change on every frame.
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "glFramebuffer")]
    public static extern ref int DefaultFramebuffer(GraphicsDevice device);

    [UnsafeAccessor(UnsafeAccessorKind.StaticMethod, Name = "DisposeContexts")]
    private static extern void DisposeContexts(GraphicsDevice? type);

    public void BeginFrame() => _sprites?.Bind();
    public void CheckDraw() => _sprites?.CheckDraw();

    public void Dispose() => Release(true);

    public void Release(bool current)
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            // MonoGame defers deletion until the next SDL event loop, which isn't running here.
            if (_saved.Count > 0) DisposeContexts(null);
        }
        finally
        {
            foreach (var (field, original) in _saved) field.SetValue(null, original);
            _saved.Clear();
            _active = false;
            _sprites?.Release(current);
        }
    }
}
