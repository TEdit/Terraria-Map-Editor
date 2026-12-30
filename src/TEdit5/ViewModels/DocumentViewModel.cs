using TEdit5.Services;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Threading.Tasks;
using Avalonia;
using TEdit.Geometry;
using TEdit.Editor;
using TEdit.Editor.Clipboard;
using TEdit.Editor.Session;
using TEdit.Editor.Undo;
using TEdit.Terraria;
using TEdit.ViewModel;
using TEdit5.ViewModels.Inspect;
using TEdit5.ViewModels.Tools;

namespace TEdit5.ViewModels;

public partial class DocumentViewModel : ReactiveObject, IDisposable
{
    [Reactive] private bool _showMaskPreview;
    [Reactive] private int _zoom = 100;
    [Reactive] private int _minZoom = 7;
    [Reactive] private int _maxZoom = 6400;
    [Reactive] private Point _cursorTileCoordinate;
    public EditorSession Session { get; }
    public string? FilePath { get => Session.FilePath; set => Session.FilePath = value; }
    public bool IsModified => Session.IsModified;
    public string? Operation => Session.Operations.PublishedName;
    internal bool NeedsAutosave => Session.NeedsAutosave;

    private Action<int, int>? _focus;
    private Action<int, bool>? _zoomHandler;

    public ToolSelectionViewModel ToolSelection { get; }
    public LayerSettings Layers => ToolSelection.Layers;
    public PasteOptions PasteOptions { get; } = new();
    public bool InstantPaste { get => ToolSelection.InstantPaste; set => ToolSelection.InstantPaste = value; }
    public TilePicker TilePicker => Session.TilePicker;
    public Selection Selection => Session.Selection;
    public World World => Session.World;
    public Services.WorldViewStateStore WorldViews { get; internal set; } = new();
    internal TEdit.Configuration.ContentVersionPreference? ContentPreference { get; set; }
    internal event Action? Saved;
    internal string? OriginalBackupPath { get => Session.OriginalBackupPath; set => Session.OriginalBackupPath = value; }
    public WorldEditor WorldEditor => Session.WorldEditor;
    public UndoManager UndoManager => Session.UndoManager;
    public InspectionState Inspection { get; }
    public ObservableCollection<ClipboardBuffer> Schematics { get; } = [];
    [Reactive] private ClipboardBuffer? _selectedSchematic;
    [Reactive] private PasteViewModel? _paste;

    public void StartPaste()
    {
        if (SelectedSchematic is not { } source || Operation != null || Paste != null) return;
        ToolSelection.SelectTool("Arrow");
        Paste = new PasteViewModel(this, source);
    }

    public void DeleteSelection(string label)
    {
        if (!Selection.IsActive || Paste != null || Operation != null) return;
        ToolSelection.FinishGesture();
        Session.DeleteSelection(label);
    }
    public event Action<SidebarTab>? PanelRequested;
    [Reactive] private Func<string, int, IProgress<ProgressChangedEventArgs>?, Task>? _exportSelection;
    [Reactive] private Func<string, RectangleInt32, IProgress<ProgressChangedEventArgs>?, Task<bool>>? _exportMapTilesAction;
    public Action<int, int, bool>? PanRequested { get; set; }
    public System.Threading.CancellationToken ExportCancellation { get; internal set; }
    public event NotifyTileChanged? TilesChanged
    {
        add => Session.TilesChanged += value;
        remove => Session.TilesChanged -= value;
    }
    public bool CanFocus => _focus != null;

    public DocumentViewModel(World world, ToolSelectionViewModel toolSelection, TilePicker tilePicker)
    {
        ToolSelection = toolSelection;
        Schematics.CollectionChanged += (_, change) =>
        {
            if (change.NewItems == null) return;
            foreach (ClipboardBuffer item in change.NewItems)
                item.Materials ??= new ClipboardMaterials(item, world.TwldData);
        };
        Session = new EditorSession(world, toolSelection.Operations, new TemporaryUndoStorage(),
            tilePicker, toolSelection.MaskSettings, toolSelection.Brush, toolSelection.Settings,
            GetSpriteCatalog)
        {
            ReportProgressAsync = async (_, _) => await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(
                () => { }, Avalonia.Threading.DispatcherPriority.Background),
            TextureSize = id =>
            {
                if (!AppTextures.IsAvailable) return default;
                using var texture = AppTextures.Open($"Tiles_{id}");
                return (texture?.Width ?? 0, texture?.Height ?? 0);
            }
        };
        Inspection = new(this);
        Session.PropertyChanged += SessionChanged;
        Session.Operations.StateChanged += OperationChanged;
    }

    private TEdit.Editor.Interaction.ISpriteCatalog GetSpriteCatalog() => Inspection.GetSprites(this);

    private void SessionChanged(object? sender, PropertyChangedEventArgs args) =>
        this.RaisePropertyChanged(args.PropertyName);

    private void OperationChanged() => this.RaisePropertyChanged(nameof(Operation));

    public void SetFocusHandler(Action<int, int>? focus)
    {
        _focus = focus;
        this.RaisePropertyChanged(nameof(CanFocus));
    }

    public void RequestFocus(int x, int y) => _focus?.Invoke(x, y);
    public void SetZoomHandler(Action<int, bool>? zoom) => _zoomHandler = zoom;
    public void RequestZoom(int direction, bool keyboard)
    {
        if (_zoomHandler != null) _zoomHandler(direction, keyboard);
        else Zoom = Math.Clamp((int)Math.Round(Zoom * (direction > 0 ? 2.0 : .5)), MinZoom, MaxZoom);
    }
    public void OpenPanel(SidebarTab id) => PanelRequested?.Invoke(id);
    public void NotifyRegion(int x, int y, int height = 1, int width = 1) => Session.NotifyRegion(x, y, height, width);

    public EditorOperation? TryBeginOperation(string text, bool allowReentry = false) =>
        EditorOperation.TryStart(Session.Operations, text, allowReentry);

    public void MarkModified() => Session.MarkModified();

    public void MarkSaved(string filePath)
    {
        Session.MarkSaved(filePath);
        OnSaved();
    }

    internal void OnSaved()
    {
        SaveContentVersion();
        Saved?.Invoke();
    }

    internal void SaveContentVersion()
    {
        if (ContentPreference is { } choice)
            WorldViews.SaveContentVersion(FilePath, choice is (null, null) ? null : choice);
    }

    public void NavigateHistory(int target)
    {
        if (Operation != null || Paste != null) return;
        if (ToolSelection.Document == this) ToolSelection.Drawing.Cancel();
        ReplayHistory(target);
    }

    internal int ReplayHistory(int target) => Session.ReplayHistory(target);

    public void Dispose()
    {
        Session.Operations.StateChanged -= OperationChanged;
        Session.PropertyChanged -= SessionChanged;
        Session.Dispose();
    }
}
