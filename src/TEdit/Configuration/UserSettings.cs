using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using TEdit.Input;
using TEdit.ViewModel;

namespace TEdit.Configuration;

public class UserSettings : INotifyPropertyChanged
{
    private Mcp.McpPreferences _mcp = new(AllowEdits: true);
    public Mcp.McpPreferences McpServer { get => _mcp; set => SetField(ref _mcp, value ?? new()); }

    private string _terrariaPath = "";
    private bool _autosave = true;
    private UpdateMode _updateMode = UpdateMode.AutoDownload;
    private LanguageSelection _language = LanguageSelection.Automatic;
    private int _telemetry = -1;
    private bool _showTextures = true;
    private int _gridSpacingX = Render.WorldGrid.DefaultSpacing;
    private int _gridSpacingY = Render.WorldGrid.DefaultSpacing;
    private int _gridOffsetX = Render.WorldGrid.DefaultOffset;
    private int _gridOffsetY = Render.WorldGrid.DefaultOffset;
    private bool _showWorldBorder;
    private float _textureVisibilityZoomLevel = 6f;
    private float _backgroundScaleZoom = 9f;
    private bool _showNews = true;
    private PixelMapColorMode _colorMode = PixelMapColorMode.Default;
    private int _spriteThumbnailSize = 64;
    private int _pickerHoldThresholdMs = 150;
    private string _telemetryDeclinedVersion = "";
    private UpdateChannel _updateChannel = UpdateChannel.Stable;
    private bool _showAllWeaponRackItems = false;
    private bool _enablePlayerEditor = false;
    private bool _showBuffRadii = false;
    private bool _showGlowMasks = true;
    private float _lightGlowIntensity = 0.5f;
    private bool _minimapBackground = false;
    private FilterManager.FilterMode _filterMode = FilterManager.FilterMode.Darken;
    private int _filterDarkenAmount = 60;
    private string _contentVersion = ContentVersionFilter.Latest;
    private int _maxBackups = 10;
    private int _scriptTimeoutSeconds = 60;
    private List<string> _pinnedWorlds = new();
    private List<string> _recentWorlds = new();
    private Dictionary<string, List<InputBinding>> _inputBindings = new();
    private IReadOnlyList<SidebarTab> _hiddenSidebarPanels = Array.Empty<SidebarTab>();
    private IReadOnlyList<SidebarTab> _sidebarPanelOrder = Array.Empty<SidebarTab>();
    private bool _showSplashScreen = true;
    private bool _showCrashReportPrompt = true;
    private bool _showTextureLoadingNotice = true;
    private bool _enableMica = true;
    private bool _highQualityBrushPreview = true;
    private WindowLaunchMode _windowLaunchMode = WindowLaunchMode.RememberLastPosition;
    private WindowBounds? _mainWindowBounds;

    private int? _steamUserId;
    private string _worldsPath = "";
    private string _steamWorldsPath = "";
    private string _steamWorkshopPath = "";

    // Tool Options
    private bool _wireChainMode = true;
    private bool _instantPaste = false;
    private bool _trackTunnelEnabled = true;
    private PaintToolPreferences? _paintTools;

    public PaintToolPreferences? PaintTools
    {
        get => _paintTools;
        set => SetField(ref _paintTools, value);
    }

    public string TerrariaPath
    {
        get => _terrariaPath;
        set => SetField(ref _terrariaPath, value ?? "");
    }

    public int? SteamUserId
    {
        get => _steamUserId;
        set => SetField(ref _steamUserId, value);
    }

    public string WorldsPath
    {
        get => _worldsPath;
        set => SetField(ref _worldsPath, value ?? "");
    }

    public string SteamWorldsPath
    {
        get => _steamWorldsPath;
        set => SetField(ref _steamWorldsPath, value ?? "");
    }

    public string SteamWorkshopPath
    {
        get => _steamWorkshopPath;
        set => SetField(ref _steamWorkshopPath, value ?? "");
    }

    public bool Autosave
    {
        get => _autosave;
        set => SetField(ref _autosave, value);
    }

    [JsonConverter(typeof(UpdateModeJsonConverter))]
    public UpdateMode UpdateMode
    {
        get => _updateMode;
        set => SetField(ref _updateMode, value);
    }

    public LanguageSelection Language
    {
        get => _language;
        set => SetField(ref _language, value);
    }

    public int Telemetry
    {
        get => _telemetry;
        set => SetField(ref _telemetry, value);
    }

    public bool ShowTextures
    {
        get => _showTextures;
        set => SetField(ref _showTextures, value);
    }

    /// <summary>Tiles between vertical grid lines.</summary>
    public int GridSpacingX
    {
        get => _gridSpacingX;
        set => SetField(ref _gridSpacingX, Render.WorldGrid.ClampSpacing(value));
    }

    /// <summary>Tiles between horizontal grid lines.</summary>
    public int GridSpacingY
    {
        get => _gridSpacingY;
        set => SetField(ref _gridSpacingY, Render.WorldGrid.ClampSpacing(value));
    }

    /// <summary>Tiles the vertical grid lines are shifted right of the world origin.</summary>
    public int GridOffsetX
    {
        get => _gridOffsetX;
        set => SetField(ref _gridOffsetX, Render.WorldGrid.ClampOffset(value));
    }

    /// <summary>Tiles the horizontal grid lines are shifted down from the world origin.</summary>
    public int GridOffsetY
    {
        get => _gridOffsetY;
        set => SetField(ref _gridOffsetY, Render.WorldGrid.ClampOffset(value));
    }

    public bool ShowWorldBorder
    {
        get => _showWorldBorder;
        set => SetField(ref _showWorldBorder, value);
    }

    public float TextureVisibilityZoomLevel
    {
        get => _textureVisibilityZoomLevel;
        set => SetField(ref _textureVisibilityZoomLevel, value);
    }

    public float BackgroundScaleZoom
    {
        get => _backgroundScaleZoom;
        set => SetField(ref _backgroundScaleZoom, value);
    }

    public bool ShowNews
    {
        get => _showNews;
        set => SetField(ref _showNews, value);
    }

    [JsonConverter(typeof(PixelMapColorModeJsonConverter))]
    public PixelMapColorMode ColorMode
    {
        get => _colorMode;
        set => SetField(ref _colorMode, value);
    }

    /// <summary>Legacy property for backward compatibility. Maps to ColorMode.</summary>
    [JsonIgnore]
    public bool RealisticColors
    {
        get => _colorMode == PixelMapColorMode.Realistic;
        set => ColorMode = value ? PixelMapColorMode.Realistic : PixelMapColorMode.Default;
    }

    public int SpriteThumbnailSize
    {
        get => _spriteThumbnailSize;
        set => SetField(ref _spriteThumbnailSize, value);
    }

    public int PickerHoldThresholdMs
    {
        get => _pickerHoldThresholdMs;
        set => SetField(ref _pickerHoldThresholdMs, Math.Clamp(value, 100, 500));
    }

    public string TelemetryDeclinedVersion
    {
        get => _telemetryDeclinedVersion;
        set => SetField(ref _telemetryDeclinedVersion, value ?? "");
    }

    [JsonConverter(typeof(UpdateChannelJsonConverter))]
    public UpdateChannel UpdateChannel
    {
        get => _updateChannel;
        set => SetField(ref _updateChannel, value);
    }

    public bool ShowAllWeaponRackItems
    {
        get => _showAllWeaponRackItems;
        set => SetField(ref _showAllWeaponRackItems, value);
    }

    public bool EnablePlayerEditor
    {
        get => _enablePlayerEditor;
        set => SetField(ref _enablePlayerEditor, value);
    }

    public IReadOnlyList<SidebarTab> HiddenSidebarPanels
    {
        get => _hiddenSidebarPanels;
        set
        {
            var panels = (value ?? Array.Empty<SidebarTab>())
                .Where(CanHideSidebarPanel).Distinct().Order().ToArray();
            if (!_hiddenSidebarPanels.SequenceEqual(panels))
                SetField(ref _hiddenSidebarPanels, Array.AsReadOnly(panels));
        }
    }

    public static bool CanHideSidebarPanel(SidebarTab panel) =>
        Enum.IsDefined(panel) && panel is not (SidebarTab.WorldProperties or SidebarTab.Sprites or SidebarTab.Clipboard);

    public bool IsSidebarPanelVisible(SidebarTab panel) => !HiddenSidebarPanels.Contains(panel);

    public IReadOnlyList<SidebarTab> SidebarPanelOrder
    {
        get => _sidebarPanelOrder;
        set
        {
            var panels = (value ?? Array.Empty<SidebarTab>()).Where(Enum.IsDefined).Distinct().ToArray();
            if (!_sidebarPanelOrder.SequenceEqual(panels))
                SetField(ref _sidebarPanelOrder, Array.AsReadOnly(panels));
        }
    }

    public void SetSidebarPanelVisible(SidebarTab panel, bool visible)
    {
        if (!CanHideSidebarPanel(panel) || IsSidebarPanelVisible(panel) == visible)
            return;

        HiddenSidebarPanels = visible
            ? HiddenSidebarPanels.Where(item => item != panel).ToArray()
            : HiddenSidebarPanels.Append(panel).ToArray();
    }

    public bool ShowBuffRadii
    {
        get => _showBuffRadii;
        set => SetField(ref _showBuffRadii, value);
    }

    public bool ShowGlowMasks
    {
        get => _showGlowMasks;
        set => SetField(ref _showGlowMasks, value);
    }

    public float LightGlowIntensity
    {
        get => _lightGlowIntensity;
        set => SetField(ref _lightGlowIntensity, Math.Clamp(value, 0f, 1f));
    }

    public bool MinimapBackground
    {
        get => _minimapBackground;
        set => SetField(ref _minimapBackground, value);
    }

    /// <summary>
    /// Terraria version whose content the pickers show ("Latest" = everything).
    /// Picker filtering only; world data is never touched. See ContentVersionFilter.
    /// </summary>
    public string ContentVersion
    {
        get => _contentVersion;
        set => SetField(ref _contentVersion, string.IsNullOrWhiteSpace(value) ? ContentVersionFilter.Latest : value);
    }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public FilterManager.FilterMode FilterMode
    {
        get => _filterMode;
        set => SetField(ref _filterMode, value);
    }

    public int FilterDarkenAmount
    {
        get => _filterDarkenAmount;
        set => SetField(ref _filterDarkenAmount, Math.Clamp(value, 0, 100));
    }

    public int MaxBackups
    {
        get => _maxBackups;
        set => SetField(ref _maxBackups, Math.Clamp(value, 1, 50));
    }

    public int ScriptTimeoutSeconds
    {
        get => _scriptTimeoutSeconds;
        set => SetField(ref _scriptTimeoutSeconds, Math.Clamp(value, 10, 300));
    }

    public List<string> PinnedWorlds
    {
        get => _pinnedWorlds;
        set => SetField(ref _pinnedWorlds, value ?? new());
    }

    public List<string> RecentWorlds
    {
        get => _recentWorlds;
        set => SetField(ref _recentWorlds, value ?? new());
    }

    public bool ShowTextureLoadingNotice
    {
        get => _showTextureLoadingNotice;
        set => SetField(ref _showTextureLoadingNotice, value);
    }

    public bool ShowSplashScreen
    {
        get => _showSplashScreen;
        set => SetField(ref _showSplashScreen, value);
    }

    public bool ShowCrashReportPrompt
    {
        get => _showCrashReportPrompt;
        set => SetField(ref _showCrashReportPrompt, value);
    }

    public bool EnableMica
    {
        get => _enableMica;
        set => SetField(ref _enableMica, value);
    }

    public bool HighQualityBrushPreview
    {
        get => _highQualityBrushPreview;
        set => SetField(ref _highQualityBrushPreview, value);
    }

    [JsonConverter(typeof(WindowLaunchModeJsonConverter))]
    public WindowLaunchMode WindowLaunchMode
    {
        get => _windowLaunchMode;
        set => SetField(ref _windowLaunchMode, value);
    }

    public WindowBounds? MainWindowBounds
    {
        get => _mainWindowBounds;
        set => SetField(ref _mainWindowBounds, value);
    }

    // ── Tool Options ──

    public bool WireChainMode
    {
        get => _wireChainMode;
        set => SetField(ref _wireChainMode, value);
    }

    public bool InstantPaste
    {
        get => _instantPaste;
        set => SetField(ref _instantPaste, value);
    }

    public bool TrackTunnelEnabled
    {
        get => _trackTunnelEnabled;
        set => SetField(ref _trackTunnelEnabled, value);
    }

    [JsonConverter(typeof(InputBindingsDictionaryJsonConverter))]
    public Dictionary<string, List<InputBinding>> InputBindings
    {
        get => _inputBindings;
        set => SetField(ref _inputBindings, value ?? new());
    }

    public event PropertyChangedEventHandler PropertyChanged;

    private void SetField<T>(ref T field, T value, [CallerMemberName] string propertyName = null)
    {
        if (Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

/// <summary>
/// Handles migration from the old string-based UpdateChannel (e.g. "") to the new enum.
/// Falls back to Stable for unrecognized or empty values.
/// </summary>
public class UpdateChannelJsonConverter : JsonConverter<UpdateChannel>
{
    public override UpdateChannel Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            var value = reader.GetString();
            if (Enum.TryParse<UpdateChannel>(value, ignoreCase: true, out var channel))
                return channel;
        }
        else if (reader.TokenType == JsonTokenType.Number)
        {
            var intValue = reader.GetInt32();
            if (Enum.IsDefined(typeof(UpdateChannel), intValue))
                return (UpdateChannel)intValue;
        }

        return UpdateChannel.Stable;
    }

    public override void Write(Utf8JsonWriter writer, UpdateChannel value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value.ToString());
    }
}

/// <summary>
/// Handles migration from the old bool CheckUpdates (true → AutoDownload, false → Disabled)
/// to the new UpdateMode enum. Supports string, number, and bool JSON values.
/// </summary>
public class UpdateModeJsonConverter : JsonConverter<UpdateMode>
{
    public override UpdateMode Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.String:
                var value = reader.GetString();
                if (Enum.TryParse<UpdateMode>(value, ignoreCase: true, out var mode))
                    return mode;
                // Legacy: "true"/"false" as strings
                if (bool.TryParse(value, out var boolVal))
                    return boolVal ? UpdateMode.AutoDownload : UpdateMode.Disabled;
                break;

            case JsonTokenType.Number:
                var intValue = reader.GetInt32();
                if (Enum.IsDefined(typeof(UpdateMode), intValue))
                    return (UpdateMode)intValue;
                break;

            case JsonTokenType.True:
                return UpdateMode.AutoDownload;

            case JsonTokenType.False:
                return UpdateMode.Disabled;
        }

        return UpdateMode.AutoDownload;
    }

    public override void Write(Utf8JsonWriter writer, UpdateMode value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value.ToString());
    }
}

/// <summary>
/// Handles migration from the old bool RealisticColors to the new PixelMapColorMode enum.
/// Supports string enum names, numbers, and bool (true → Realistic, false → Default).
/// Also handles old "RealisticColors" key being deserialized as this property.
/// </summary>
public class PixelMapColorModeJsonConverter : JsonConverter<PixelMapColorMode>
{
    public override PixelMapColorMode Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.String:
                var value = reader.GetString();
                if (Enum.TryParse<PixelMapColorMode>(value, ignoreCase: true, out var mode))
                    return mode;
                // Legacy: "true"/"false" as strings
                if (bool.TryParse(value, out var boolVal))
                    return boolVal ? PixelMapColorMode.Realistic : PixelMapColorMode.Default;
                break;

            case JsonTokenType.Number:
                var intValue = reader.GetInt32();
                if (Enum.IsDefined(typeof(PixelMapColorMode), intValue))
                    return (PixelMapColorMode)intValue;
                break;

            case JsonTokenType.True:
                return PixelMapColorMode.Realistic;

            case JsonTokenType.False:
                return PixelMapColorMode.Default;
        }

        return PixelMapColorMode.Default;
    }

    public override void Write(Utf8JsonWriter writer, PixelMapColorMode value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value.ToString());
    }
}

public class WindowLaunchModeJsonConverter : JsonConverter<WindowLaunchMode>
{
    public override WindowLaunchMode Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            var value = reader.GetString();
            if (Enum.TryParse<WindowLaunchMode>(value, ignoreCase: true, out var mode))
                return mode;
        }
        else if (reader.TokenType == JsonTokenType.Number)
        {
            var intValue = reader.GetInt32();
            if (Enum.IsDefined(typeof(WindowLaunchMode), intValue))
                return (WindowLaunchMode)intValue;
        }

        return WindowLaunchMode.CenterScreen;
    }

    public override void Write(Utf8JsonWriter writer, WindowLaunchMode value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value.ToString());
    }
}
