using Microsoft.Extensions.DependencyInjection;

namespace TEdit5.Editor;

internal static class MouseToolRegistration
{
    public static void AddMouseTools(this IServiceCollection services)
    {
        services.AddSingleton<IMouseTool, ArrowTool>();
        services.AddSingleton<IMouseTool, BrushTool>();
        services.AddSingleton<IMouseTool, ShapeTool>();
        services.AddSingleton<IMouseTool, HammerTool>();
        services.AddSingleton<IMouseTool, FillTool>();
        services.AddSingleton<IMouseTool, MorphTool>();
        services.AddSingleton<IMouseTool, SpriteTool>();
        services.AddSingleton<IMouseTool, PasteTool>();
        services.AddSingleton<IMouseTool, PointTool>();
        services.AddSingleton<IMouseTool, PickerTool>();
        services.AddSingleton<IMouseTool, PencilTool>();
        services.AddSingleton<IMouseTool, SelectTool>();
    }
}
