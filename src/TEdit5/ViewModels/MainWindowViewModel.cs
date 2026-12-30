using System;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using TEdit;
using TEdit.Properties;
using TEdit.Editor.Session;
using TEdit.ViewModel;
using TEdit5.Services;

namespace TEdit5.ViewModels;

public partial class MainWindowViewModel : ReactiveObject, IDisposable
{
    public IDocumentService DocumentService { get; }
    public ToolSelectionViewModel ToolSelection { get; }
    public EditorPreferences Preferences { get; }
    public SidebarViewModel Sidebar { get; }
    public static string Product { get; } = typeof(App).Assembly.GetCustomAttribute<AssemblyProductAttribute>()!.Product;
    public static string DisplayVersion { get; } = FormatVersion(
        typeof(App).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? typeof(App).Assembly.GetName().Version!.ToString(3));
    public static string ProductTitle { get; } = $"{Product} {DisplayVersion}";

    // Keep the beta number a separate SemVer identifier for updates, but use the short release label in the UI.
    internal static string FormatVersion(string version) => Regex.Replace(version.Split('+', 2)[0],
        @"^([0-9]+\.[0-9]+)\.0-beta\.?(0|[1-9][0-9]*)$", "$1-beta$2");

    public string WindowTitle => SelectedDocument is { } doc
        ? $"{(doc.IsModified ? "*" : "")}{doc.World.Title} — {ProductTitle}" : ProductTitle;
    internal bool IsRunningTask => _busy;
    public bool IsIdle => !_busy && SelectedDocument?.Operation == null;
    public bool CanEdit => IsIdle && SelectedDocument != null;
    public bool HasWorld => SelectedDocument != null;
    public string Status => _busy && ProgressText.Length > 0 ? ProgressText : SelectedDocument?.Operation ?? ProgressText;
    [Reactive] private int _progressPercentage;
    [Reactive] private string _progressText = string.Empty;
    private DocumentViewModel? _selectedDocument;
    private bool _busy;

    public MainWindowViewModel(IDocumentService documentService, ToolSelectionViewModel toolSelection,
        EditorPreferences? preferences = null)
    {
        DocumentService = documentService;
        ToolSelection = toolSelection;
        Preferences = preferences ?? new();
        ToolSelection.Layers = Preferences.Layers;
        ToolSelection.RestorePreferences(Preferences);
        Sidebar = new(Preferences);
    }

    public DocumentViewModel? SelectedDocument
    {
        get => _selectedDocument;
        set
        {
            if (value == _selectedDocument) return;
            value?.Session.Activate();
            if (_selectedDocument is { } old)
            {
                old.PropertyChanged -= DocumentChanged;
                old.Saved -= DocumentSaved;
                old.World.PropertyChanged -= WorldChanged;
                old.PanelRequested -= Sidebar.Open;
            }
            ToolSelection.Selection = value?.Selection;
            ToolSelection.Document = value;
            if (value != null)
            {
                value.WorldViews = Preferences.WorldViews;
                value.Inspection.SpriteDataDirectory = Preferences.SpriteDataDirectory;
                value.ContentPreference ??= value.WorldViews.GetContentVersion(value.FilePath) ?? new();
                value.PropertyChanged += DocumentChanged;
                value.Saved += DocumentSaved;
                value.World.PropertyChanged += WorldChanged;
                value.PanelRequested += Sidebar.Open;
            }
            this.RaiseAndSetIfChanged(ref _selectedDocument, value);
            RefreshContentVersion();
            Sidebar.SetWorld(value);
            this.RaisePropertyChanged(nameof(WindowTitle));
            this.RaisePropertyChanged(nameof(HasWorld));
            NotifyAvailability();
        }
    }

    private void WorldChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(TEdit.Terraria.World.Title)) this.RaisePropertyChanged(nameof(WindowTitle));
    }

    private void DocumentChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(DocumentViewModel.IsModified)) this.RaisePropertyChanged(nameof(WindowTitle));
        if (args.PropertyName == nameof(DocumentViewModel.Operation)) NotifyAvailability();
    }

    private void NotifyAvailability()
    {
        this.RaisePropertyChanged(nameof(IsIdle));
        this.RaisePropertyChanged(nameof(CanEdit));
        this.RaisePropertyChanged(nameof(Status));
    }

    public async Task OpenAsync(string path)
    {
        if (!IsIdle)
        {
            ReportOpen(WorldLoadResult.Busy);
            return;
        }
        using var operation = EditorOperation.TryStart(ToolSelection.Operations, Language.menu_file_open, allowNoWorld: true);
        if (operation == null) return;
        try
        {
            await RunAsync(async progress =>
            {
                var world = await DocumentService.Files.OpenAsync(path, progress);
                InstallWorld(world, path);
            });
            ReportOpen(WorldLoadResult.Loaded);
        }
        catch (Exception error)
        {
            DesktopDiagnostics.Warn("world.open.failed", error);
            throw;
        }
    }

    public void ReplaceDocument(DocumentViewModel next)
    {
        using var change = EditorOperation.TryStart(ToolSelection.Operations, "Replace world",
            allowReentry: true, publishState: false, allowNoWorld: true);
        if (change == null) throw new InvalidOperationException(Language.scripting_busy);
        ToolSelection.FinishGesture();
        var previous = DocumentService.Documents.ToArray();
        // WPF carries clipboard buffers across loads. Paste previews and undo belong to the world.
        if (SelectedDocument is { } current && current != next)
        {
            foreach (var buffer in current.Schematics)
                next.Schematics.Add(buffer);
            if (current.SelectedSchematic is { } selected && current.Schematics.Contains(selected))
                next.SelectedSchematic = selected;
        }
        SelectedDocument = null;
        DocumentService.Documents.Clear();
        DocumentService.Documents.Add(next);
        SelectedDocument = next;
        foreach (var document in previous)
            if (document != next) document.Dispose();
    }

    public Task SaveAsync(string path, SaveTarget? target = null) => SaveAsync(new WorldSave(path, target));

    internal async Task SaveAsync(WorldSave save)
    {
        if (!CanEdit || SelectedDocument is not { } doc) return;
        ToolSelection.FinishGesture();
        using var operation = doc.TryBeginOperation(Language.progress_saving_world);
        if (operation == null) return;
        await RunAsync(progress => DocumentService.SaveAsync(doc, save, progress));
    }

    internal async Task AutosaveAsync()
    {
        if (!Preferences.Autosave || !IsIdle || SelectedDocument is not { NeedsAutosave: true, Paste: null } doc)
            return;
        ToolSelection.FinishGesture();
        using var operation = doc.TryBeginOperation(Language.menu_file_autosave);
        if (operation == null) return;
        await RunAsync(progress => DocumentService.AutosaveAsync(doc, progress));
    }

    internal async Task RunAsync(Func<IProgress<ProgressChangedEventArgs>, Task> work)
    {
        _busy = true;
        NotifyAvailability();
        bool completed = false;
        var progress = new Progress<ProgressChangedEventArgs>(args =>
        {
            if (completed) return;
            ProgressPercentage = args.ProgressPercentage;
            ProgressText = ProgressLocalization.Translate(args.UserState)?.ToString() ?? string.Empty;
            this.RaisePropertyChanged(nameof(Status));
        });
        try { await work(progress); }
        finally
        {
            completed = true;
            _busy = false;
            ProgressPercentage = 0;
            ProgressText = string.Empty;
            NotifyAvailability();
        }
    }

    public void Dispose()
    {
        SelectedDocument = null;
        ToolSelection.Operations.TrySetWorld(null);
        Preferences.WorldViews.Flush();
        foreach (var doc in DocumentService.Documents) doc.Dispose();
        DocumentService.Documents.Clear();
    }
}
