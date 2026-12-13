using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TEdit.Properties;
using TEdit.ViewModel;
using TEdit5.Services;

namespace TEdit5.ViewModels.Tools;

public sealed record LanguageChoice(string? Code, string Label)
{
    public override string ToString() => Label;
}

/// <summary>Owns a private copy of editable settings until the user accepts the dialog.</summary>
public sealed partial class SettingsViewModel : ReactiveObject
{
    private readonly string? _originalFolder;
    private readonly string? _originalLanguage;
    private string _search = string.Empty;
    private string? _worldFolder;
    private LanguageChoice _selectedLanguage;

    public IReadOnlyList<LanguageChoice> Languages { get; }
    public SidebarViewModel Sidebar { get; }
    public ShortcutDraft Shortcuts { get; }
    public int ScriptTimeoutSeconds { get; set; }
    public bool Autosave { get; set; }
    public bool FilterVanillaWorldContent { get; set; }
    public bool FilterTModLoaderWorldContent { get; set; }
    public UpdateMode UpdateMode { get; set; }
    public UpdateChannel UpdateChannel { get; set; }
    public bool ShowNews { get; set; }
    public bool ShowSplashScreen { get; set; }
    public int PickerHoldThresholdMs { get; set; }
    public bool ShowCrashReportPrompt { get; set; }
    public bool EnableMica { get; set; }
    public bool EnableTelemetry { get; set; }
    private readonly bool _initialTelemetry;
    private readonly bool _reportingConfigured;
    public WindowLaunchMode WindowLaunchMode { get; set; }
    public int MaxBackups { get; set; }
    public string? TerrariaPath { get; set; }
    public string? SteamWorldsPath { get; set; }
    public string? SteamWorkshopPath { get; set; }
    public string? ModFolder { get; set; }
    public bool RefreshTextures { get; set; }
    public string RefreshTexturesLabel => Language.ResourceManager.GetString("settings_rescan_textures", Language.Culture)!;
    [Reactive] private bool _showExplorerOnStart;
    public bool EnablePlayerEditor
    {
        get => Sidebar.Preferences.EnablePlayerEditor;
        set
        {
            if (value == EnablePlayerEditor) return;
            Sidebar.Preferences.EnablePlayerEditor = value;
            Sidebar.SetWorld(null);
            this.RaisePropertyChanged();
        }
    }

    public SettingsViewModel(EditorPreferences source, IEnumerable<(string Code, string Label)> languages)
    {
        Shortcuts = new ShortcutDraft(source);
        ScriptTimeoutSeconds = source.ScriptTimeoutSeconds;
        Autosave = source.Autosave;
        FilterVanillaWorldContent = source.FilterVanillaWorldContent;
        FilterTModLoaderWorldContent = source.FilterTModLoaderWorldContent;
        UpdateMode = source.UpdateMode;
        UpdateChannel = source.UpdateChannel;
        ShowNews = source.ShowNews;
        ShowSplashScreen = source.ShowSplashScreen;
        PickerHoldThresholdMs = source.PickerHoldThresholdMs;
        ShowCrashReportPrompt = source.ShowCrashReportPrompt;
        EnableMica = source.EnableMica;
        _reportingConfigured = source.Reporting != null;
        EnableTelemetry = _initialTelemetry = DiagnosticConsent.Decision(source) == true;
        WindowLaunchMode = source.WindowLaunchMode;
        MaxBackups = source.MaxBackups;
        TerrariaPath = source.TerrariaPath;
        SteamWorldsPath = source.SteamWorldsPath;
        SteamWorkshopPath = source.SteamWorkshopPath;
        ModFolder = source.ModFolder;
        CopyLayers(source.Layers, Layers);
        BuildCatalog();
        _worldFolder = _originalFolder = source.WorldFolder;
        _originalLanguage = source.Language;
        _showExplorerOnStart = source.ShowExplorerOnStart;
        Languages = [
            new(null, Language.enum_LanguageSelection_Automatic),
            .. languages.Select(pair => new LanguageChoice(pair.Code, pair.Label))
        ];
        _selectedLanguage = Languages.FirstOrDefault(item => item.Code == source.Language) ?? Languages[0];
        Sidebar = new SidebarViewModel(new EditorPreferences
        {
            EnablePlayerEditor = source.EnablePlayerEditor,
            Hidden = [.. source.Hidden],
            PanelOrder = [.. source.PanelOrder]
        });
    }

    public LanguageChoice SelectedLanguage
    {
        get => _selectedLanguage;
        set
        {
            if (value == null) return;
            this.RaiseAndSetIfChanged(ref _selectedLanguage, value);
            this.RaisePropertyChanged(nameof(LanguageChanged));
        }
    }

    public bool LanguageChanged => SelectedLanguage.Code != _originalLanguage;

    public string? WorldFolder
    {
        get => _worldFolder;
        set
        {
            this.RaiseAndSetIfChanged(ref _worldFolder, value);
            this.RaisePropertyChanged(nameof(CanSave));
        }
    }

    public bool CanSave => string.IsNullOrWhiteSpace(WorldFolder) || WorldFolder == _originalFolder ||
        (Path.IsPathFullyQualified(WorldFolder.Trim()) && Directory.Exists(WorldFolder.Trim()));

    public string Search
    {
        get => _search;
        set
        {
            this.RaiseAndSetIfChanged(ref _search, value ?? string.Empty);
            this.RaisePropertyChanged(nameof(ShowLanguage));
            this.RaisePropertyChanged(nameof(ShowStartup));
            this.RaisePropertyChanged(nameof(ShowPlayer));
            this.RaisePropertyChanged(nameof(ShowGeneral));
            this.RaisePropertyChanged(nameof(ShowPaths));
            this.RaisePropertyChanged(nameof(ShowPanels));
            this.RaisePropertyChanged(nameof(ShowMcp));
            this.RaisePropertyChanged(nameof(NoResults));
        }
    }

    private bool Matches(string? text) =>
        text?.Contains(Search.Trim(), StringComparison.CurrentCultureIgnoreCase) == true;

    public bool ShowLanguage => Matches(Language.settings_category_general) ||
        Matches(Language.settings_language) || Matches(Language.settings_language_desc);
    public bool ShowStartup => Matches(Language.settings_category_general) ||
        Matches(Language.settings_window_launch_mode) || Matches(Language.settings_window_launch_mode_desc) ||
        Matches(Language.world_explorer_title);
    public bool ShowPlayer => Matches(Language.settings_category_experimental) ||
        Matches(Language.settings_enable_player_editor) || Matches(Language.settings_enable_player_editor_desc);
    public bool ShowGeneral => ShowLanguage || ShowStartup || HasMatches(Language.settings_category_general);
    public bool ShowPaths => HasMatches(Language.settings_category_paths) || Matches(Language.settings_category_paths) || Matches(Language.settings_worlds_path)
        || Matches(Language.settings_worlds_path_desc) || Matches(RefreshTexturesLabel);
    public bool ShowPanels => Matches(Language.ResourceManager.GetString("sidebar_panels_title", Language.Culture)) ||
        Sidebar.Panels.Any(panel => (Sidebar.Available(panel.Id) || panel.Id == SidebarTab.NbtExplorer)
            && Matches(Language.ResourceManager.GetString(panel.NameKey, Language.Culture)));
    public bool ShowMcp => Matches(McpTitle) || Matches(Language.mcp_enable) || Matches(Language.agent_connect);
    public bool NoResults => !ShowGeneral && !ShowPaths && !ShowPlayer && !ShowPanels && !ShowMcp && !Categories.Keys.Any(HasMatches);

    public bool Apply(MainWindowViewModel model)
    {
        if (!CanSave) return false;
        var settings = model.Preferences;
        CopyLayers(Layers, model.ToolSelection.Layers);
        if (model.SelectedDocument?.Inspection is { Filter: { } filter } inspection)
            inspection.Filter = filter with
            {
                Hide = Layers.FilterMode == TEdit.ViewModel.FilterManager.FilterMode.Hide,
                Darken = Layers.FilterDarkenAmount / 100d
            };
        if (model.SelectedDocument?.Inspection.Sprites is { } browser)
            browser.ThumbnailSize = Layers.SpriteThumbnailSize;
        settings.Language = SelectedLanguage.Code;
        static string? Clean(string? path) => string.IsNullOrWhiteSpace(path) ? null : path.Trim();
        settings.ScriptTimeoutSeconds = Math.Clamp(ScriptTimeoutSeconds, 10, 300);
        settings.Autosave = Autosave;
        settings.FilterVanillaWorldContent = FilterVanillaWorldContent;
        settings.FilterTModLoaderWorldContent = FilterTModLoaderWorldContent;
        model.RefreshContentVersion();
        settings.UpdateMode = UpdateMode;
        settings.UpdateChannel = UpdateChannel;
        settings.ShowNews = ShowNews;
        settings.ShowSplashScreen = ShowSplashScreen;
        settings.PickerHoldThresholdMs = PickerHoldThresholdMs;
        settings.ShowCrashReportPrompt = ShowCrashReportPrompt;
        settings.EnableMica = EnableMica;
        if (EnableTelemetry != _initialTelemetry && _reportingConfigured == (settings.Reporting != null))
            DiagnosticConsent.SetPreference(settings, EnableTelemetry);
        settings.WindowLaunchMode = WindowLaunchMode;
        settings.MaxBackups = MaxBackups;
        settings.TerrariaPath = Clean(TerrariaPath);
        settings.SteamWorldsPath = Clean(SteamWorldsPath);
        settings.SteamWorkshopPath = Clean(SteamWorkshopPath);
        settings.ModFolder = Clean(ModFolder);
        settings.ShowExplorerOnStart = ShowExplorerOnStart;
        settings.EnablePlayerEditor = EnablePlayerEditor;
        settings.WorldFolder = string.IsNullOrWhiteSpace(WorldFolder) ? null : WorldFolder.Trim();
        settings.Hidden = [.. Sidebar.Preferences.Hidden];
        settings.PanelOrder = [.. Sidebar.Preferences.PanelOrder];
        Shortcuts.Apply(settings);
        model.Sidebar.SetWorld(model.SelectedDocument);
        return true;
    }
}
