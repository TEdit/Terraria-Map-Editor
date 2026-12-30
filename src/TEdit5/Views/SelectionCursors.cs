using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using TEdit.Editor;

namespace TEdit5.Views;

// Native cursors follow the pointer even when the renderer is busy updating a large selection.
internal sealed class SelectionCursors : IDisposable
{
    private readonly Dictionary<SelectionCombine, Cursor> _cursors = [];
    public Cursor Move { get; } = new(StandardCursorType.SizeAll);

    public Cursor For(SelectionCombine mode)
    {
        if (_cursors.TryGetValue(mode, out var cursor)) return cursor;
        using var image = new RenderTargetBitmap(new PixelSize(32, 32));
        using (var draw = image.CreateDrawingContext())
        {
            var crosshair = Geometry.Parse("M1,10.5 H8 M13,10.5 H20 M10.5,1 V8 M10.5,13 V20");
            draw.DrawGeometry(null, new Pen(Brushes.Black, 3), crosshair);
            draw.DrawGeometry(null, new Pen(Brushes.White), crosshair);
            string? mark = mode switch
            {
                SelectionCombine.Add => "M18,23 H28 M23,18 V28",
                SelectionCombine.Subtract => "M18,23 H28",
                SelectionCombine.Intersect => "M19,27 V22 A4,4 0 0 1 27,22 V27",
                SelectionCombine.Xor => "M19,19 L27,27 M19,27 L27,19",
                _ => null
            };
            if (mark != null)
            {
                draw.DrawEllipse(Brushes.Black, new Pen(Brushes.White), new Point(23, 23), 8, 8);
                draw.DrawGeometry(null, new Pen(Brushes.White, 2), Geometry.Parse(mark));
            }
        }
        return _cursors[mode] = new Cursor(image, new PixelPoint(10, 10));
    }

    public void Dispose()
    {
        foreach (var cursor in _cursors.Values) cursor.Dispose();
        Move.Dispose();
    }
}
