using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using System;
using System.Linq;
using TEdit.Properties;

namespace TEdit5.Controls.WorldRenderEngine.Layers;

public class NoSkiaCustomDrawOp : ICustomDrawOperation
{
    private readonly IImmutableGlyphRunReference _noSkia;

    internal static GlyphRun CreateMessage()
    {
        var text = Language.ResourceManager.GetString("renderer_skia_unavailable", Language.Culture)!;
        var typeface = Typeface.Default.GlyphTypeface;
        var glyphs = text.Select(ch => typeface.CharacterToGlyphMap.GetGlyph(ch)).ToArray();
        return new GlyphRun(typeface, 12, text.AsMemory(), glyphs);
    }

    public NoSkiaCustomDrawOp(Rect bounds, GlyphRun noSkia)
    {
        Bounds = bounds;
        _noSkia = noSkia.TryCreateImmutableGlyphRunReference();
    }

    public void Dispose()
    {
        _noSkia?.Dispose();
    }

    public Rect Bounds { get; }
    public bool HitTest(Point p) => false;
    public bool Equals(ICustomDrawOperation? other) => false;

    public void Render(ImmediateDrawingContext context)
    {
        var leaseFeature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
        if (leaseFeature == null)
        {
            context.DrawGlyphRun(Brushes.Black, _noSkia);
        }
        else
        {
            // do nothing
        }
    }
}
