using System;
using System.Runtime.InteropServices;
using Avalonia.OpenGL;

namespace TEdit5.Controls.WorldRenderEngine;

// Avalonia.Native uses CGL core. Adapt only MonoGame's SpriteBatch calls, leaving
// Avalonia's own GL dispatch untouched. DesktopGlContext enforces one active device.
internal sealed unsafe class MacSpriteGl
{
    private const int ArrayBuffer = 0x8892, ElementArrayBuffer = 0x8893, StreamDraw = 0x88E0;
    private const int Triangles = 4, UnsignedShort = 0x1403, Float = 0x1406, UnsignedByte = 0x1401;
    private static MacSpriteGl? _current;
    private readonly GlInterface _gl;
    private readonly int _vao, _vertices, _indices;
    private int _arrayBinding, _elementBinding;
    private nint _position, _color, _texCoord;
    private Exception? _failure;

    public MacSpriteGl(GlInterface gl)
    {
        _gl = gl;
        _vao = gl.GenVertexArray();
        _vertices = gl.GenBuffer();
        _indices = gl.GenBuffer();
        Bind();
        _current = this;
    }

    public void Bind() => _gl.BindVertexArray(_vao);

    public void CheckDraw()
    {
        if (_failure != null) throw new InvalidOperationException("macOS SpriteBatch failed.", _failure);
    }

    public void Release(bool current)
    {
        _current = null;
        if (!current) return;
        _gl.DeleteVertexArray(_vao);
        _gl.DeleteBuffer(_vertices);
        _gl.DeleteBuffer(_indices);
    }

    // MonoGame caches native pointers. Static entry points survive context recreation.
    public nint GetProcAddress(string name) => name switch
    {
        "glShaderSource" => (nint)(delegate* unmanaged<int, int, nint*, int*, void>)&ShaderSource,
        "glBindBuffer" => (nint)(delegate* unmanaged<int, int, void>)&BindBuffer,
        "glVertexAttribPointer" => (nint)(delegate* unmanaged<int, int, int, byte, int, nint, void>)&VertexAttribPointer,
        "glDrawElements" => (nint)(delegate* unmanaged<int, int, int, nint, void>)&DrawElements,
        _ => _gl.GetProcAddress(name)
    };

    internal static string CoreShader(string source)
    {
        source = source.TrimStart();
        if (source.StartsWith("#version", StringComparison.Ordinal))
        {
            int end = source.IndexOf('\n');
            if (end < 0 || source[..end].TrimEnd() is not ("#version 110" or "#version 120" or "#version 130" or "#version 140"))
                return source;
            source = source[(end + 1)..];
        }
        bool vertex = source.Contains("gl_Position", StringComparison.Ordinal);
        return "#version 150\n" + (vertex ? "" : "out vec4 spriteColor;\n") +
            source.Replace("attribute ", "in ").Replace("varying ", vertex ? "out " : "in ")
                .Replace("gl_FragColor", "spriteColor").Replace("texture2D(", "texture(");
    }

    [UnmanagedCallersOnly]
    private static void ShaderSource(int shader, int count, nint* strings, int* lengths)
    {
        if (_current is not { } self) return;
        try
        {
            var gl = self._gl;
            if (count != 1)
            {
                gl.ShaderSource(shader, count, (nint)strings, (nint)lengths);
                return;
            }
            string source = lengths == null || *lengths < 0
                ? Marshal.PtrToStringUTF8(*strings)!
                : Marshal.PtrToStringUTF8(*strings, *lengths)!;
            gl.ShaderSourceString(shader, CoreShader(source));
        }
        catch (Exception error) { self._failure = error; }
    }

    // Track MonoGame's bindings separately from our streaming buffers. A pointer
    // supplied with a bound buffer is an offset and must never be read as memory.
    [UnmanagedCallersOnly]
    private static void BindBuffer(int target, int buffer)
    {
        if (_current is not { } self) return;
        try
        {
            if (target == ArrayBuffer)
            {
                self._arrayBinding = buffer;
                self._position = self._color = self._texCoord = 0;
            }
            if (target == ElementArrayBuffer) self._elementBinding = buffer;
            self._gl.BindBuffer(target, buffer);
        }
        catch (Exception error) { self._failure = error; }
    }

    // SpriteBatcher pins VertexPositionColorTexture[] until DrawElements returns.
    // Record the position pointer and use offsets into our streaming buffer for GL.
    [UnmanagedCallersOnly]
    private static void VertexAttribPointer(int location, int size, int type, byte normalized, int stride, nint data)
    {
        if (_current is not { } self) return;
        try
        {
            int offset = (stride, type, size) switch
            {
                (24, Float, 3) => 0,
                (24, UnsignedByte, 4) => 12,
                (24, Float, 2) => 16,
                _ => -1
            };
            if (offset < 0 || self._arrayBinding != 0)
            {
                self._gl.VertexAttribPointer(location, size, type, normalized, stride, data);
                return;
            }
            if (offset == 0) self._position = data;
            if (offset == 12) self._color = data;
            if (offset == 16) self._texCoord = data;
            self._gl.BindBuffer(ArrayBuffer, self._vertices);
            self._gl.VertexAttribPointer(location, size, type, normalized, stride, offset);
        }
        catch (Exception error) { self._failure = error; }
    }

    [UnmanagedCallersOnly]
    private static void DrawElements(int mode, int count, int type, nint indices)
    {
        if (_current is not { } self) return;
        try
        {
            var gl = self._gl;
            nint position = self._position;
            bool sprite = position != 0 && self._color == position + 12 && self._texCoord == position + 16;
            self._position = self._color = self._texCoord = 0;
            if (self._elementBinding != 0 && self._arrayBinding != 0)
            {
                gl.DrawElements(mode, count, type, indices);
                return;
            }
            if (self._elementBinding != 0 || self._arrayBinding != 0 || !sprite || mode != Triangles || type != UnsignedShort || indices == 0 ||
                count is <= 0 or > 98304 || count % 6 != 0)
            {
                // Report outside the native callback.
                self._failure = new NotSupportedException("Expected an indexed MonoGame SpriteBatch draw.");
                return;
            }

            // MonoGame 3.8.6.1 submits four vertices and six ushort indices per sprite.
            gl.BufferData(ArrayBuffer, count / 6 * 4 * 24, position, StreamDraw);
            gl.BindBuffer(ElementArrayBuffer, self._indices);
            gl.BufferData(ElementArrayBuffer, count * sizeof(ushort), indices, StreamDraw);
            gl.DrawElements(mode, count, type, 0);
        }
        catch (Exception error) { self._failure = error; }
    }
}
