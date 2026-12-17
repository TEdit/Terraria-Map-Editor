using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using SkiaSharp;

namespace Microsoft.Xna.Framework.Graphics;

// SkSL ports of the two MonoGame effects, embedded under the names the shared renderer loads.
// Children: "sprite" is the batch texture. The others are texture parameters in viewport space.
public sealed class Effect : IDisposable
{
    private readonly SKRuntimeEffect _program;
    public EffectParameters Parameters { get; } = new();
    /// <summary>True when the program takes viewport coordinates and a map to texture coordinates per sprite.</summary>
    internal bool UsesViewport { get; }

    public Effect(GraphicsDevice device, byte[] source)
    {
        _program = SKRuntimeEffect.CreateShader(Encoding.UTF8.GetString(source), out var errors)
            ?? throw new InvalidOperationException(errors);
        UsesViewport = _program.Uniforms.Contains("spriteMap");
    }

    internal SKShader Apply(SKShader sprite, Color tint, float[]? spriteMap = null)
    {
        var uniforms = new SKRuntimeEffectUniforms(_program)
        {
            ["tint"] = new[] { tint.R / 255f, tint.G / 255f, tint.B / 255f, tint.A / 255f }
        };
        var children = new SKRuntimeEffectChildren(_program) { ["sprite"] = sprite };
        if (spriteMap != null) uniforms["spriteMap"] = spriteMap;
        foreach (var name in _program.Uniforms)
            if (name is not ("tint" or "spriteMap")) uniforms[name] = Parameters[name].Number;
        foreach (var name in _program.Children)
            if (name != "sprite") children[name] = Parameters[name].Texture!.Shader;
        return _program.ToShader(uniforms, children);
    }

    public void Dispose() => _program.Dispose();

    public sealed class EffectParameters
    {
        private readonly Dictionary<string, EffectParameter> _values = [];
        public EffectParameter this[string name] =>
            _values.TryGetValue(name, out var value) ? value : _values[name] = new EffectParameter();
    }

    public sealed class EffectParameter
    {
        internal float Number { get; private set; }
        internal Texture2D? Texture { get; private set; }
        public void SetValue(float value) => Number = value;
        public void SetValue(Texture2D? value) => Texture = value;
        // Skia applies the projection, so the matrix is accepted and unused.
        public void SetValue(Matrix value) { }
    }
}
