using Avalonia.Controls;
using Avalonia.Data.Converters;
using TEdit.Editor;
using TEdit.Properties;

namespace TEdit5.Views.Tools;

public partial class PaintOptionsView : UserControl
{
    public static int RightAngle => 90;
    public static int MiterAngle => 45;

    public PaintOptionsView() => InitializeComponent();

    public static readonly FuncValueConverter<PaintMode, bool> ShowRoute = new(mode =>
        mode is PaintMode.Wire or PaintMode.Track or PaintMode.Platform);
    public static readonly FuncValueConverter<PaintMode, bool> ShowSprites = new(mode => mode == PaintMode.Sprites);
    public static readonly FuncValueConverter<TrackMode, string> TrackHelp = new(mode => mode switch
    {
        TrackMode.Booster => Language.tool_paint_track_booster_tooltip,
        TrackMode.Pressure => Language.tool_paint_track_pressure_tooltip,
        TrackMode.Hammer => Language.tool_paint_track_hammer_tooltip,
        _ => string.Empty
    });
}
