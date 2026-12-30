using System.Collections.Generic;
using System.Linq;
using TEdit.Properties;
using TEdit5.Editor;
using TEdit5.Services;

namespace TEdit5.ViewModels.Tools;

/// <summary>The WPF rail order is independent of which tools the host has registered.</summary>
public sealed record ToolSlot(string Name, string Title, IMouseTool? Tool)
{
    public bool IsAvailable => Tool != null;
    public bool HasFlyout => Name is "Shape" or "Selection";
    public string ToolTip { get; init; } = Title;

    // The prototype calls Selection "Select". Use the WPF name for shortcuts and views.
    internal static string ToolName(IMouseTool tool) => tool.Name == "Select" ? "Selection" : tool.Name;

    public static IReadOnlyList<ToolSlot> Create(IReadOnlyList<IMouseTool> tools, EditorPreferences? preferences = null)
    {
        preferences ??= new EditorPreferences();
        ToolSlot Slot(string name, string label)
        {
            var action = name switch
            {
                "Paste" => "edit.paste",
                "Sprite2" => "tool.sprite",
                _ => "tool." + name.ToLowerInvariant()
            };
            var shortcut = ShortcutBindings.GetBindings(preferences, action).FirstOrDefault();
            return new(name, label, tools.FirstOrDefault(t => ToolName(t) == name))
            {
                ToolTip = shortcut == null ? label : $"{label} ({shortcut})"
            };
        }

        return [
            Slot("Paste", Language.tool_paste_title),
            Slot("Arrow", Language.tool_arrow_title),
            Slot("Selection", Language.tool_selection_title),
            Slot("Picker", Language.tool_picker_title),
            Slot("Pencil", Language.tool_pencil_title),
            Slot("Brush", Language.tool_brush_title),
            Slot("Shape", Language.tool_brush_shape_label),
            Slot("Hammer", Language.tool_hammer_title),
            Slot("Fill", Language.tool_fill_title),
            Slot("Point", Language.tool_point_title),
            Slot("Sprite2", Language.tool_sprite2_title),
            Slot("Morph", Language.tool_morph_title)
        ];
    }
}
