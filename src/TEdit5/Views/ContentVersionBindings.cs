using System;
using Avalonia.Controls;
using TEdit.Configuration;

namespace TEdit5.Views;

internal static class ContentVersionBindings
{
    // Sidebars are cached while detached. Refresh on reattachment without rooting a closed document.
    internal static void ObserveContentVersion(this Control control, Action refresh)
    {
        control.AttachedToVisualTree += (_, _) =>
        {
            ContentVersionFilter.Changed += refresh;
            refresh();
        };
        control.DetachedFromVisualTree += (_, _) => ContentVersionFilter.Changed -= refresh;
    }
}
