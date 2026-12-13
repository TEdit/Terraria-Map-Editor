using System.Collections.Generic;
using System.Linq;
using TEdit.Properties;
using TEdit5.Editor;

namespace TEdit5.ViewModels.Tools;

/// <summary>The WPF rail order is independent of which tools the host has registered.</summary>
public sealed record ToolSlot(string Name, string Title, IMouseTool? Tool)
{
    public bool IsAvailable => Tool != null;

    // The prototype calls Selection "Select". Use the WPF name for shortcuts and views.
    internal static string ToolName(IMouseTool tool) => tool.Name == "Select" ? "Selection" : tool.Name;

    public static IReadOnlyList<ToolSlot> Create(IReadOnlyList<IMouseTool> tools)
    {
        ToolSlot Slot(string name, string label) => new(name, label, tools.FirstOrDefault(t =>
            ToolName(t) == name));

        return [
            Slot("Paste", Language.tool_paste_title),
            Slot("Arrow", Language.tool_arrow_title),
            Slot("Selection", Language.tool_selection_title),
            Slot("Picker", Language.tool_picker_title),
            Slot("Pencil", Language.tool_pencil_title),
            Slot("Brush", Language.tool_brush_title),
            Slot("Hammer", Language.tool_hammer_title),
            Slot("Fill", Language.tool_fill_title),
            Slot("Point", Language.tool_point_title),
            Slot("Sprite2", Language.tool_sprite2_title),
            Slot("Morph", Language.tool_morph_title)
        ];
    }
}
