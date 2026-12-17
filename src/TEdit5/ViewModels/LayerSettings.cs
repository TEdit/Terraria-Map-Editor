using System;
using System.Text.Json;
using TEdit.ViewModel;
using TEdit.Render;
using TEdit5.Services;

namespace TEdit5.ViewModels;

public sealed partial class LayerSettings : ReactiveObject
{
    // Declared here rather than on fields, so the JSON generator can see them.
    [Reactive] public partial bool ShowTextures { get; set; } = true;
    [Reactive] public partial PixelMapColorMode ColorMode { get; set; }
    [Reactive] public partial bool ShowGrid { get; set; } = true;
    [Reactive] public partial int GridSpacingX { get; set; } = WorldGrid.DefaultSpacing;
    [Reactive] public partial int GridSpacingY { get; set; } = WorldGrid.DefaultSpacing;
    [Reactive] public partial int GridOffsetX { get; set; } = WorldGrid.DefaultOffset;
    [Reactive] public partial int GridOffsetY { get; set; } = WorldGrid.DefaultOffset;
    [Reactive] public partial bool HighQualityBrushPreview { get; set; } = true;
    [Reactive] public partial bool ShowAllWeaponRackItems { get; set; }
    [Reactive] public partial int SpriteThumbnailSize { get; set; } = 64;
    [Reactive] public partial FilterManager.FilterMode FilterMode { get; set; } = FilterManager.FilterMode.Darken;
    [Reactive] public partial int FilterDarkenAmount { get; set; } = 60;
    [Reactive] public partial bool ShowBackgrounds { get; set; } = true;
    [Reactive] public partial bool ShowWalls { get; set; } = true;
    [Reactive] public partial bool ShowTiles { get; set; } = true;
    [Reactive] public partial bool ShowCoatings { get; set; } = true;
    [Reactive] public partial bool ShowGlowMasks { get; set; } = true;
    [Reactive] public partial float LightGlowIntensity { get; set; } = .5f;
    [Reactive] public partial bool ShowLiquid { get; set; } = true;
    [Reactive] public partial bool ShowActuators { get; set; } = true;
    [Reactive] public partial bool ShowRedWires { get; set; } = true;
    [Reactive] public partial bool ShowBlueWires { get; set; } = true;
    [Reactive] public partial bool ShowGreenWires { get; set; } = true;
    [Reactive] public partial bool ShowYellowWires { get; set; } = true;
    [Reactive] public partial bool ShowWireTransparency { get; set; } = true;
    [Reactive] public partial bool ShowPoints { get; set; } = true;
    [Reactive] public partial bool ShowBuffRadii { get; set; }
    [Reactive] public partial bool MinimapBackground { get; set; }
    [Reactive] public partial bool ShowWorldBorder { get; set; }
    [Reactive] public partial bool WorldBorderOverlay { get; set; }
    [Reactive] public partial bool ShowNbtOverlay { get; set; }
    [Reactive] public partial float TextureVisibilityZoomLevel { get; set; } = 6;
    [Reactive] public partial float BackgroundScaleZoom { get; set; } = 9;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool ShowAllWires
    {
        get => ShowRedWires && ShowBlueWires && ShowGreenWires && ShowYellowWires;
        set => ShowRedWires = ShowBlueWires = ShowGreenWires = ShowYellowWires = value;
    }

    private LayerSettings? _stored;
    private bool _sessionChange;
    internal LayerSettings ForStorage => _stored ?? this;

    internal void SetForSession(Action<LayerSettings, bool> set, bool value)
    {
        // Snapshot once, before the first temporary change. Keep bindings and renderer
        // subscriptions on this live object and mirror subsequent user changes only.
        _stored ??= JsonSerializer.Deserialize(
            JsonSerializer.Serialize(this, EditorJsonContext.Default.LayerSettings), EditorJsonContext.Default.LayerSettings)!;
        _sessionChange = true;
        try { set(this, value); }
        finally { _sessionChange = false; }
    }

    public LayerSettings()
    {
        PropertyChanged += (_, args) =>
        {
            if (_stored != null && !_sessionChange && args.PropertyName is { } name &&
                name != nameof(ShowAllWires) && typeof(LayerSettings).GetProperty(name) is { CanWrite: true } property)
                property.SetValue(_stored, property.GetValue(this));

            if (args.PropertyName is nameof(ShowRedWires) or nameof(ShowBlueWires)
                or nameof(ShowGreenWires) or nameof(ShowYellowWires))
                this.RaisePropertyChanged(nameof(ShowAllWires));
        };
    }
}
