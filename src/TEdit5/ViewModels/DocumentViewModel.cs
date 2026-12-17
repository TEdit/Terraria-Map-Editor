using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Reactive.Disposables;
using System.Threading.Tasks;
using Avalonia;
using TEdit.Geometry;
using TEdit.Editor;
using TEdit.Editor.Clipboard;
using TEdit.Editor.Undo;
using TEdit.Terraria;
using TEdit.ViewModel;
using TEdit5.ViewModels.Inspect;
using TEdit5.ViewModels.Tools;

namespace TEdit5.ViewModels;

public partial class DocumentViewModel : ReactiveObject, IDisposable
{
    [Reactive] private int _zoom = 100;
    [Reactive] private int _minZoom = 7;
    [Reactive] private int _maxZoom = 6400;
    [Reactive] private Point _cursorTileCoordinate;
    [Reactive] private string? _filePath;
    [Reactive] private bool _isModified;
    [Reactive] private string? _operation;
    private bool _propertiesChanged;
    private UndoHistoryEntry? _savedEdit;
    private UndoHistoryEntry? _autosavedEdit;
    private bool _pendingAutosave;
    internal bool NeedsAutosave => _pendingAutosave || CurrentEdit != _autosavedEdit;

    internal void MarkAutosaved()
    {
        _autosavedEdit = CurrentEdit;
        _pendingAutosave = false;
    }
    private Action<int, int>? _focus;
    private Action<int, bool>? _zoomHandler;

    public ToolSelectionViewModel ToolSelection { get; }
    public LayerSettings Layers => ToolSelection.Layers;
    public PasteOptions PasteOptions { get; } = new();
    public bool InstantPaste { get => ToolSelection.InstantPaste; set => ToolSelection.InstantPaste = value; }
    public TilePicker TilePicker { get; }
    public Selection Selection { get; } = new();
    public World World { get; }
    public Services.WorldViewStateStore WorldViews { get; internal set; } = new();
    internal TEdit.Configuration.ContentVersionPreference? ContentPreference { get; set; }
    internal event Action? Saved;
    internal string? OriginalBackupPath { get; set; }
    public WorldEditor WorldEditor { get; }
    public UndoManager UndoManager { get; }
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
        var area = Selection.SelectionArea;
        World.ClearArea(area, UndoManager, (x, y) => NotifyRegion(x, y));
        UndoManager.SaveUndo(label);
    }
    public event Action<SidebarTab>? PanelRequested;
    [Reactive] private Func<string, int, IProgress<ProgressChangedEventArgs>?, Task>? _exportSelection;
    [Reactive] private Func<string, RectangleInt32, IProgress<ProgressChangedEventArgs>?, Task<bool>>? _exportMapTilesAction;
    public Action<int, int, bool>? PanRequested { get; set; }
    public System.Threading.CancellationToken ExportCancellation { get; internal set; }
    public event NotifyTileChanged? TilesChanged;
    public bool CanFocus => _focus != null;

    public DocumentViewModel(World world, ToolSelectionViewModel toolSelection, TilePicker tilePicker)
    {
        World = world;
        Inspection = new(this);
        ToolSelection = toolSelection;
        TilePicker = tilePicker;
        UndoManager = new UndoManager(world, NotifyRegion, RefreshModified);
        WorldEditor = new WorldEditor(tilePicker, toolSelection.MaskSettings, world, Selection, UndoManager, NotifyRegion)
        {
            Brush = toolSelection.Brush
        };
        world.PropertyChanged += WorldChanged;
    }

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
    public void NotifyRegion(int x, int y, int height = 1, int width = 1) => TilesChanged?.Invoke(x, y, height, width);

    public IDisposable? TryBeginOperation(string text)
    {
        if (Operation != null) return null;
        Operation = text;
        return Disposable.Create(() => Operation = null);
    }

    // Compare entry identity so editing after undo cannot accidentally land on a saved index.
    private UndoHistoryEntry? CurrentEdit => UndoManager.History.Take(UndoManager.CurrentIndex)
        .LastOrDefault(entry => entry.Selection == null);

    private void RefreshModified() => IsModified = _propertiesChanged || CurrentEdit != _savedEdit;

    private void WorldChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (Operation == null && args.PropertyName != nameof(World.LastSave))
            MarkModified();
    }

    public void MarkModified()
    {
        _pendingAutosave = true;
        _propertiesChanged = true;
        IsModified = true;
    }

    public void MarkSaved(string filePath)
    {
        OriginalBackupPath = null;
        FilePath = filePath;
        SaveContentVersion();
        _propertiesChanged = false;
        _savedEdit = CurrentEdit;
        MarkAutosaved();
        RefreshModified();
        Saved?.Invoke();
    }

    internal void SaveContentVersion()
    {
        if (ContentPreference is { } choice)
            WorldViews.SaveContentVersion(FilePath, choice is (null, null) ? null : choice);
    }

    public void NavigateHistory(int target)
    {
        if (Operation == null) ReplayHistory(target);
    }

    // The caller owns the document operation. Returns the number of distinct tiles restored.
    internal int ReplayHistory(int target)
    {
        if (target < 0 || target > UndoManager.History.Count) return 0;
        var tiles = new HashSet<Vector2Int32>();
        while (UndoManager.CurrentIndex != target)
        {
            int before = UndoManager.CurrentIndex;
            var changed = before > target ? UndoManager.Undo() : UndoManager.Redo();
            if (before == UndoManager.CurrentIndex) break;
            foreach (var p in changed) NotifyRegion(p.X, p.Y, 1, 1);
            tiles.UnionWith(changed);
        }
        RefreshModified();
        return tiles.Count;
    }

    public void Dispose()
    {
        World.PropertyChanged -= WorldChanged;
        WorldEditor.Dispose();
    }
}
