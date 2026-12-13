using System;
using System.Text.Json;
using TEdit.ViewModel;
using TEdit.Render;

namespace TEdit5.ViewModels;

public sealed partial class LayerSettings : ReactiveObject
{
    [Reactive] private bool _showTextures = true;
    [Reactive] private PixelMapColorMode _colorMode;
    [Reactive] private bool _showGrid = true;
    [Reactive] private int _gridSpacingX = WorldGrid.DefaultSpacing;
    [Reactive] private int _gridSpacingY = WorldGrid.DefaultSpacing;
    [Reactive] private int _gridOffsetX = WorldGrid.DefaultOffset;
    [Reactive] private int _gridOffsetY = WorldGrid.DefaultOffset;
    [Reactive] private bool _highQualityBrushPreview = true;
    [Reactive] private bool _showAllWeaponRackItems;
    [Reactive] private int _spriteThumbnailSize = 64;
    [Reactive] private FilterManager.FilterMode _filterMode = FilterManager.FilterMode.Darken;
    [Reactive] private int _filterDarkenAmount = 60;
    [Reactive] private bool _showBackgrounds = true;
    [Reactive] private bool _showWalls = true;
    [Reactive] private bool _showTiles = true;
    [Reactive] private bool _showCoatings = true;
    [Reactive] private bool _showGlowMasks = true;
    [Reactive] private float _lightGlowIntensity = .5f;
    [Reactive] private bool _showLiquid = true;
    [Reactive] private bool _showActuators = true;
    [Reactive] private bool _showRedWires = true;
    [Reactive] private bool _showBlueWires = true;
    [Reactive] private bool _showGreenWires = true;
    [Reactive] private bool _showYellowWires = true;
    [Reactive] private bool _showWireTransparency = true;
    [Reactive] private bool _showPoints = true;
    [Reactive] private bool _showBuffRadii;
    [Reactive] private bool _minimapBackground;
    [Reactive] private bool _showWorldBorder;
    [Reactive] private bool _worldBorderOverlay;
    [Reactive] private bool _showNbtOverlay;
    [Reactive] private float _textureVisibilityZoomLevel = 6;
    [Reactive] private float _backgroundScaleZoom = 9;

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
        _stored ??= JsonSerializer.Deserialize<LayerSettings>(JsonSerializer.Serialize(this))!;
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
