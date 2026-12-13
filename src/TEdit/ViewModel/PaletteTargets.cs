using System.Collections.Generic;
using TEdit.Editor;
using TEdit.Properties;

namespace TEdit.ViewModel;

// The eyedropper preset and matching masks do not choose what Replace writes.
internal static class PaletteTargets
{
    internal static string Describe(TilePicker picker)
    {
        var targets = new List<string>();
        bool sprites = picker.PaintMode == PaintMode.Sprites;
        if (picker.PaintMode == PaintMode.TileAndWall || (sprites && !picker.IsEraser))
        {
            if (!sprites && picker.TileStyleActive) targets.Add(Language.tool_paint_tile_title);
            if (!sprites && picker.WallStyleActive) targets.Add(Language.tool_paint_wall_title);
            if (picker.TilePaintActive) targets.Add(Language.mask_section_tile_paint);
            if (picker.WallPaintActive) targets.Add(Language.mask_section_wall_paint);
            if (picker.EnableTileCoating) targets.Add(Language.mask_section_tile_coatings);
            if (picker.EnableWallCoating) targets.Add(Language.mask_section_wall_coatings);
            if (picker.ExtrasActive && picker.BrickStyleActive) targets.Add(Language.tool_paint_brickstyle);
            if (sprites ? picker.Actuator || picker.ActuatorInActive : picker.ExtrasActive)
                targets.Add(Language.tool_paint_extras);
        }
        else
        {
            targets.Add(picker.PaintMode switch
            {
                PaintMode.Wire => Language.PaintMode_Wire,
                PaintMode.Liquid => Language.PaintMode_Liquid,
                PaintMode.Sprites => Language.PaintMode_Sprites,
                PaintMode.Track => Language.PaintMode_Track,
                PaintMode.Platform => Language.PaintMode_Platform,
                _ => Language.common_none
            });
        }
        if (picker.IsEraser && targets.Count > 0) targets.Insert(0, Language.tool_paint_eraser_tooltip);
        return string.Format(Language.palette_changes, targets.Count == 0 ? Language.common_none : string.Join(" · ", targets));
    }
}
