using TEdit.Editor.Tools;

namespace TEdit.Configuration;

internal static class WireRoutingRestore
{
    internal static void RestoreWireRouting(this PaintToolPreferences preferences, PencilTool pencil, BrushTool brushTool)
    {
        if (preferences.PencilRouting is { } pencilRouting)
            pencil.SetWireState(pencilRouting.Enabled, pencilRouting.ValidMode, pencilRouting.VerticalFirst);
        if (preferences.BrushRouting is { } brushRouting)
            brushTool.SetWireState(brushRouting.Enabled, brushRouting.ValidMode, brushRouting.VerticalFirst);
    }
}
