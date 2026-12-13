using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace TEdit5.Views;

internal static class CompactListScroll
{
    // At small heights the default 50-DIP wheel step can skip an entire row.
    // Keep the selection and editor focus untouched while moving the viewport.
    public static void Attach(ListBox list, double rowHeight)
    {
        double remainder = 0;
        list.AddHandler(InputElement.PointerWheelChangedEvent, (_, e) =>
        {
            if (e.Delta.Y == 0 || e.KeyModifiers != KeyModifiers.None || list.Scroll is not { } scroll ||
                scroll.Viewport.Height >= 50 + rowHeight || scroll.Extent.Height <= scroll.Viewport.Height) return;

            // Account for fractional display scaling and taller mod group headers.
            var first = list.GetRealizedContainers().FirstOrDefault(c => c.Bounds.Bottom > scroll.Offset.Y + .5);
            if (first == null || first.Bounds.Height <= 0) return;
            remainder -= e.Delta.Y;
            double steps = Math.Truncate(remainder);
            remainder -= steps;
            if (steps != 0)
            {
                double step = Math.Min(first.Bounds.Height, scroll.Viewport.Height);
                double top = first.Bounds.Top;
                double offset = scroll.Offset.Y;
                if (steps < 0 && offset > top + .5) offset = top + step;
                else if (steps > 0 && first.Bounds.Height <= step) offset = top;
                scroll.Offset = scroll.Offset.WithY(offset + steps * step);
            }
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
    }
}
