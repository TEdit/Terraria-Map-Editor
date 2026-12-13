using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using TEdit.ViewModel;
using TEdit5.ViewModels;

namespace TEdit5.Services;

public sealed class EditorPreferences
{
    private static readonly string PathName = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TEdit5", "desktop.json");

    public string? Language { get; set; }
    internal bool Persist { get; private set; }
    public bool FilterVanillaWorldContent { get; set; }
    public bool FilterTModLoaderWorldContent { get; set; } = true;
    [JsonIgnore] internal WorldViewStateStore WorldViews { get; set; } = new();
    public string? WorldFolder { get; set; }
    public string? TerrariaPath { get; set; }
    public string? SteamWorkshopPath { get; set; }
    public string? SteamWorldsPath { get; set; }
    public string? ModFolder { get; set; }
    public int ScriptTimeoutSeconds { get; set; } = 60;
    public bool Autosave { get; set; } = true;
    public UpdateMode UpdateMode { get; set; } = UpdateMode.AutoDownload;
    public UpdateChannel UpdateChannel { get; set; } = DesktopStartup.DefaultUpdateChannel();
    public bool ShowNews { get; set; } = true;
    public bool ShowSplashScreen { get; set; } = true;
    public int PickerHoldThresholdMs { get; set; } = 150;
    public bool ShowCrashReportPrompt { get; set; } = true;
    public int Telemetry { get; set; } = -1;
    public string? ReportingPolicy { get; set; }
    public bool? AllowErrorReports { get; set; }
    [JsonIgnore] internal DiagnosticReporting? Reporting { get; set; }
    [JsonIgnore] internal string? ActiveReportingPolicy { get; set; }
    private int _maxBackups = 10;
    public int MaxBackups { get => _maxBackups; set => _maxBackups = Math.Clamp(value, 1, 50); }
    public TEdit.Mcp.McpPreferences McpServer { get; set; } = new();
    public bool ShowExplorerOnStart { get; set; } = true;
    public WindowLaunchMode WindowLaunchMode { get; set; } = WindowLaunchMode.RememberLastPosition;
    public TEdit.Configuration.WindowBounds? MainWindowBounds { get; set; }
    public bool EnableMica { get; set; } = true;
    public bool EnablePlayerEditor { get; set; }
    [JsonIgnore]
    public LayerSettings Layers { get; set; } = new();

    // Keep the existing desktop.json schema while the running view has temporary overrides.
    [JsonInclude, JsonPropertyName(nameof(Layers))]
    internal LayerSettings StoredLayers
    {
        get => Layers.ForStorage;
        set => Layers = value ?? new();
    }
    public SidebarTab[] PanelOrder { get; set; } = [];
    public HashSet<SidebarTab> Hidden { get; set; } = [];
    public double PanelWidth { get; set; } = 440;

    private Dictionary<string, string[]> _shortcuts = [];
    public event Action? ShortcutsChanged;
    public Dictionary<string, string[]> Shortcuts
    {
        get => _shortcuts;
        set
        {
            _shortcuts = value ?? [];
            ShortcutsChanged?.Invoke();
        }
    }

    public static EditorPreferences Load()
    {
        var views = new WorldViewStateStore(Path.Combine(Path.GetDirectoryName(PathName)!, "worldViewState.json"));
        try
        {
            if (File.Exists(PathName) && JsonSerializer.Deserialize<EditorPreferences>(File.ReadAllText(PathName)) is { } settings)
            {
                settings.PanelOrder ??= [];
                settings.Layers ??= new();
                settings.McpServer ??= new();
                settings.Hidden ??= [];
                settings.Hidden.RemoveWhere(id => !SidebarDefinition.CanHide(id));
                settings.PanelWidth = Math.Clamp(settings.PanelWidth, 200, 600);
                settings.Persist = true;
                settings.WorldViews = views;
                return settings;
            }
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            Trace.TraceWarning(e.ToString());
        }
        return new() { Persist = true, WorldViews = views };
    }

    public void Save()
    {
        if (!Persist) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
            File.WriteAllText(PathName + ".tmp", JsonSerializer.Serialize(this));
            File.Move(PathName + ".tmp", PathName, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning(e.ToString());
        }
    }
}
