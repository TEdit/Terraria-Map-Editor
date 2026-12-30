using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace TEdit5.Views.Tools;

public partial class ToolSelectorView : UserControl
{
    public ToolSelectorView() => InitializeComponent();

    public static readonly FuncValueConverter<string, Geometry?> Icon = new(name => name switch
    {
        "Arrow" => EditorIcons.Get("Cursor24"),
        "Selection" => EditorIcons.Get("SelectObject24"),
        "Pencil" => EditorIcons.Get("Edit24"),
        "Brush" => EditorIcons.Get("PaintBrush24"),
        "Shape" => EditorIcons.Get("SelectObject24"),
        "Paste" => EditorIcons.Get("ClipboardPaste24"),
        "Picker" => EditorIcons.Get("Eyedropper24"),
        "Hammer" => EditorIcons.Get("HammerIcon"),
        "Fill" => EditorIcons.Get("PaintBucket24"),
        "Point" => EditorIcons.Get("Location24"),
        "Sprite2" => EditorIcons.Get("Couch20"),
        "Morph" => EditorIcons.Get("TreeEvergreen20"),
        _ => null
    });
}
