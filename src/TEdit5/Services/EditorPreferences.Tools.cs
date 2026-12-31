using TEdit.Configuration;

namespace TEdit5.Services;

public sealed partial class EditorPreferences
{
    public TEdit5.ViewModels.PalettePreferences? Palette { get; set; }
    public PaintToolPreferences? PaintTools { get; set; }
    public bool TrackTunnelEnabled { get; set; } = true;
    public bool WireChainMode { get; set; } = true;
    public bool InstantPaste { get; set; }
}
