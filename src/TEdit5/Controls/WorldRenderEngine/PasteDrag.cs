using System;
using Avalonia;
using TEdit5.ViewModels.Tools;

namespace TEdit5.Controls.WorldRenderEngine;

// Edge signs describe the moving side. Zero on both axes moves the selection.
internal readonly record struct PasteDrag(int StartX, int StartY, int Width, int Height,
    int MouseX, int MouseY, int EdgeX, int EdgeY)
{
    public static (int X, int Y) HitTest(PasteViewModel paste, Point pointer, Point origin, double zoom, double scale)
    {
        double x = (paste.X - origin.X) * zoom, y = (paste.Y - origin.Y) * zoom;
        double w = paste.Width * zoom, h = paste.Height * zoom;
        double tolerance = Math.Max(3 / scale, zoom * .25);
        if (w < tolerance * 2 || h < tolerance * 2) return default;
        for (int dx = -1; dx <= 1; dx++)
        for (int dy = -1; dy <= 1; dy++)
            if ((dx != 0 || dy != 0) &&
                Math.Abs(pointer.X - x - (dx + 1) * w * .5) <= tolerance &&
                Math.Abs(pointer.Y - y - (dy + 1) * h * .5) <= tolerance)
                return (dx, dy);
        return default;
    }

    public void Move(PasteViewModel paste, int x, int y)
    {
        int dx = x - MouseX, dy = y - MouseY;
        if (EdgeX == 0 && EdgeY == 0)
        {
            paste.X = StartX + dx;
            paste.Y = StartY + dy;
            return;
        }
        if (EdgeX != 0)
        {
            paste.Width = Math.Min(Width + dx * EdgeX, EdgeX < 0 ? StartX + Width : paste.MaxWidth);
            if (EdgeX < 0) paste.X = StartX + Width - paste.Width;
        }
        if (EdgeY != 0)
        {
            paste.Height = Math.Min(Height + dy * EdgeY, EdgeY < 0 ? StartY + Height : paste.MaxHeight);
            if (EdgeY < 0) paste.Y = StartY + Height - paste.Height;
        }
    }
}
