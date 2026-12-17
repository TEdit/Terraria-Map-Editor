using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using TEdit.ViewModel;
using TEdit5.ViewModels;

namespace TEdit5.Services;

public sealed partial class EditorPreferences
{
    private static readonly string PathName = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TEdit5", "desktop.json");

    public string? Language { get; set; }
    internal bool Persist { get; private set; }
    public bool FilterVanillaWorldContent { get; set; }
    public bool FilterTModLoaderWorldContent { get; set; } = true;
    [JsonIgnore] internal WorldViewStateStore WorldViews { get; set; } = new();
    [JsonIgnore] internal string? SpriteDataDirectory { get; set; }
    public string? WorldFolder { get; set; }
    public string? TerrariaPath { get; set; }
    public string? SteamWorkshopPath { get; set; }
    public string? SteamWorldsPath { get; set; }
    public List<string> RecentWorlds { get; set; } = [];

    internal void RememberWorld(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        var full = Path.GetFullPath(path);
        var paths = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        if (!paths.Equals(ViewModels.Inspect.WorldExplorerViewModel.WorldPath(full), full) ||
            paths.Equals(Path.GetDirectoryName(full), DocumentService.BackupDirectory) ||
            paths.Equals(Path.GetDirectoryName(full), DocumentService.AutosaveDirectory)) return;
        RecentWorlds ??= [];
        RecentWorlds.RemoveAll(p => paths.Equals(p, full));
        RecentWorlds.Insert(0, full);
        if (RecentWorlds.Count > 20) RecentWorlds.RemoveRange(20, RecentWorlds.Count - 20);
    }
    public string? ModFolder { get; set; }
    public int ScriptTimeoutSeconds { get; set; } = 60;
    public bool Autosave { get; set; } = true;
    public UpdateMode UpdateMode { get; set; } = UpdateMode.AutoDownload;
    public UpdateChannel UpdateChannel { get; set; } = DesktopStartup.DefaultUpdateChannel();
    public bool ShowNews { get; set; } = true;
    public bool ShowSplashScreen { get; set; } = true;
    public bool ShowTextureLoadingNotice { get; set; } = true;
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
            if (File.Exists(PathName) && JsonSerializer.Deserialize(File.ReadAllText(PathName), EditorJsonContext.Default.EditorPreferences) is { } settings)
            {
                settings.PanelOrder ??= [];
                settings.Layers ??= new();
                settings.McpServer ??= new();
                settings.Hidden ??= [];
                settings.Hidden.RemoveWhere(id => !SidebarDefinition.CanHide(id));
                settings.PanelWidth = Math.Clamp(settings.PanelWidth, 200, 600);
                settings.Persist = true;
                settings.WorldViews = views;
                settings.SpriteDataDirectory = Path.GetDirectoryName(PathName);
                return settings;
            }
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            DesktopDiagnostics.Warn("preferences.load.failed", e);
        }
        return new() { Persist = true, WorldViews = views, SpriteDataDirectory = Path.GetDirectoryName(PathName) };
    }

    public void Save()
    {
        if (!Persist) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
            File.WriteAllText(PathName + ".tmp", JsonSerializer.Serialize(this, EditorJsonContext.Default.EditorPreferences));
            File.Move(PathName + ".tmp", PathName, true);
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            DesktopDiagnostics.Warn("preferences.save.failed", e);
        }
    }
}
