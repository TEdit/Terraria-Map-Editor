using System;
using System.ComponentModel;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using TEdit.Editor;
using TEdit.Properties;
using TEdit.Editor.Interaction;
using TEdit.Terraria;
using TEdit.Terraria.DataModel;

namespace TEdit5.Views.Tools;

/// <summary>Bind the enum itself. The display label can change without changing the model value.</summary>
public sealed class ToolOptions : ComboBox
{
    protected override Type StyleKeyOverride => typeof(ComboBox);

    public Type Options
    {
        set => ItemsSource = Enum.GetValues(value);
    }

    public ToolOptions()
    {
        ItemTemplate = new FuncDataTemplate<Enum>((option, _) =>
        {
            if (option == null) return null;
            var label = Label(option);
            var text = new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            var icon = option switch
            {
                BrickStyle brick => BrickIcon(brick),
                MaskMode mode => MaskIcon(mode),
                _ => null
            };
            Control content = icon != null
                ? new DockPanel { Children = { icon, text } }
                : text;
            if (option is MaskMode)
                content.SizeChanged += (_, e) => text.IsVisible = e.NewSize.Width > 36;
            if (option is SelectionCombine) return content; // The picker shows the current shortcuts.
            ToolTip.SetTip(content, option is MaskMode && ToolTip.GetTip(this) is string hint && !IsDropDownOpen
                ? $"{label}{Environment.NewLine}{hint}" : label);
            return content;
        });
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SelectedItemProperty)
            Classes.Set("activeMask", SelectedItem is MaskMode mode && mode != MaskMode.Off);
    }

    private static Control MaskIcon(MaskMode mode)
    {
        const string circle = "M7,1 A6,6 0 1 1 7,13 A6,6 0 1 1 7,1 Z";
        Control icon = mode switch
        {
            MaskMode.Off => EditorIcons.Create("Dismiss20", 14),
            MaskMode.Match => EditorIcons.Create("Checkmark20", 14),
            _ => new Avalonia.Controls.Shapes.Path
            {
                Width = 14, Height = 14, Stretch = Stretch.None, Stroke = Brushes.White, StrokeThickness = 1.4,
                Data = Geometry.Parse(mode == MaskMode.Empty ? circle : circle + " M3,3 L11,11")
            }
        };
        icon.Margin = new Thickness(0, 0, 6, 0);
        icon.VerticalAlignment = VerticalAlignment.Center;
        return icon;
    }

    private static Control BrickIcon(BrickStyle style)
    {
        // Preserve the empty upper half of a half brick when rendering at 14 DIP.
        var outline = style switch
        {
            BrickStyle.HalfBrick => "M0,7 H14 V14 H0 Z",
            BrickStyle.SlopeTopRight => "M0,0 L14,14 H0 Z",
            BrickStyle.SlopeTopLeft => "M14,0 V14 H0 Z",
            BrickStyle.SlopeBottomRight => "M0,0 H14 L0,14 Z",
            BrickStyle.SlopeBottomLeft => "M0,0 H14 V14 Z",
            _ => "M0,0 H14 V14 H0 Z"
        };
        return new Avalonia.Controls.Shapes.Path
        {
            Width = 14, Height = 14, Stretch = Stretch.None, Data = Geometry.Parse(outline),
            Fill = Brushes.White, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center
        };
    }

    public static string Label(Enum option) => option switch
    {
        TEdit5.Editor.Figure.Rectangle => Language.SelectionShape_Rectangle,
        TEdit5.Editor.Figure.Ellipse => Language.SelectionShape_Ellipse,
        TEdit5.Editor.Figure.Polygon => Language.SelectionShape_Polygon,
        TEdit5.Editor.Figure.Arrow => Language.tool_arrow_title,
        TEdit5.Editor.Figure.Cross or BrushShape.Cross => Language.tileentity_x,
        TEdit5.Editor.Figure figure when Enum.TryParse<BrushShape>(figure.ToString(), out var tip) => Label(tip),
        SelectionShape.Brush => Language.tool_brush_title,
        WandMatch.Tile => Language.mask_section_tile,
        WandMatch.Wall => Language.mask_section_wall,
        WandMatch.TilePaint => Language.mask_section_tile_paint,
        WandMatch.WallPaint => Language.mask_section_wall_paint,
        WandMatch.Liquid => Language.mask_section_liquid_type,
        WandMatch.Exact => Language.mask_preset_exact,
        MorphMode.SafeConvert => Language.MorphBiome_SafeConversion,
        MorphMode.GenerateBiome => Language.MorphBiome_DestructiveConversion,
        _ => Language.ResourceManager.GetString($"{option.GetType().Name}_{option}", Language.Culture)
            ?? Language.ResourceManager.GetString($"enum_{option.GetType().Name}_{option}", Language.Culture)
            ?? option.GetType().GetField(option.ToString())?.GetCustomAttribute<DescriptionAttribute>()?.Description
            ?? Language.common_none
    };
}
