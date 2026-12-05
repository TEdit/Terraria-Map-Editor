using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Forms;
using TEdit.Configuration;

namespace TEdit.UI;

internal static class WindowPlacement
{
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);

    public static WindowBounds? Capture(Window window)
    {
        var target = PresentationSource.FromVisual(window)?.CompositionTarget;
        var restored = window.RestoreBounds;
        if (target == null || restored.IsEmpty)
            return null;

        // Save screen coordinates for monitor selection, using the same units as Screen.WorkingArea.
        var screenBounds = Rect.Transform(restored, target.TransformToDevice);
        return new WindowBounds(
            (int)Math.Round(screenBounds.Left), (int)Math.Round(screenBounds.Top),
            (int)Math.Round(screenBounds.Width), (int)Math.Round(screenBounds.Height));
    }

    public static void Restore(nint window, WindowBounds saved)
    {
        if (saved.Width <= 0 || saved.Height <= 0 ||
            (long)saved.Left + saved.Width > int.MaxValue || (long)saved.Top + saved.Height > int.MaxValue)
        {
            return;
        }

        var rectangle = new Rectangle(saved.Left, saved.Top, saved.Width, saved.Height);
        var workArea = Screen.FromRectangle(rectangle).WorkingArea;
        if (workArea.Width <= 0 || workArea.Height <= 0)
            return;

        var bounds = FitToWorkAreas(rectangle, workArea, Screen.AllScreens.Select(screen => screen.WorkingArea));
        SetWindowPos(window, nint.Zero, bounds.Left, bounds.Top, bounds.Width, bounds.Height, SWP_NOZORDER | SWP_NOACTIVATE);
    }

    internal static Rectangle FitToWorkAreas(Rectangle saved, Rectangle nearestArea, IEnumerable<Rectangle> workAreas)
    {
        // A window can intentionally span more than one screen.
        var visibleArea = workAreas.Select(area => Rectangle.Intersect(area, saved))
            .Sum(overlap => (long)overlap.Width * overlap.Height);
        if (visibleArea == (long)saved.Width * saved.Height)
            return saved;

        var width = Math.Min(saved.Width, nearestArea.Width);
        var height = Math.Min(saved.Height, nearestArea.Height);
        var left = Math.Clamp(saved.Left, nearestArea.Left, nearestArea.Right - width);
        var top = Math.Clamp(saved.Top, nearestArea.Top, nearestArea.Bottom - height);
        return new Rectangle(left, top, width, height);
    }
}
