using System;
using System.Collections.Generic;
using System.ComponentModel;
using ReactiveUI;
using TEdit.Editor.Clipboard;
using TEdit.Editor.Interaction;
using System.Threading.Tasks;
using TEdit.Editor.Undo;
using TEdit.Geometry;
using TEdit.Scripting.Execution;
using TEdit.Terraria;

namespace TEdit.Editor.Session;

public sealed record ClipboardFilter(Func<int, bool> ExcludeWall, Func<int, bool> ExcludeLiquid,
    Func<int, bool> ExcludeWire, Func<World, int, int, bool> ExcludeTile);

/// <summary>One world's editing state. The host shares its coordinator across world replacements.</summary>
public sealed class EditorSession : ReactiveObject, IDisposable
{
    public WorldOperationCoordinator Operations { get; }
    public World World { get; }
    public Selection Selection { get; } = new();
    public TilePicker TilePicker { get; }
    public TileMaskSettings MaskSettings { get; }
    public BrushSettings Brush { get; }
    public ToolSettings Tools { get; }
    private readonly Func<ISpriteCatalog>? _sprites;
    private SpriteCatalog? _defaultSprites;
    public ISpriteCatalog Sprites => _sprites?.Invoke() ?? (_defaultSprites ??= new SpriteCatalog(World));
    /// <summary>Report completed units and let the host service input between batches.</summary>
    public Func<int, int, ValueTask> ReportProgressAsync { get; init; } = (_, _) => ValueTask.CompletedTask;
    public Func<ushort, (int Width, int Height)>? TextureSize { get; init; }

    public WorldEditor WorldEditor { get; }
    public UndoManager UndoManager { get; }
    public event NotifyTileChanged? TilesChanged;

    private bool _propertiesChanged;
    private UndoHistoryEntry? _savedEdit;
    private UndoHistoryEntry? _autosavedEdit;
    private bool _pendingAutosave;
    private bool _isModified;
    private string? _filePath;
    private string? _originalBackupPath;

    public bool IsModified
    {
        get => _isModified;
        private set => this.RaiseAndSetIfChanged(ref _isModified, value);
    }

    public string? FilePath
    {
        get => _filePath;
        set
        {
            using var operation = EnterMutation();
            this.RaiseAndSetIfChanged(ref _filePath, value);
        }
    }

    public string? OriginalBackupPath
    {
        get => _originalBackupPath;
        set
        {
            using var operation = EnterMutation();
            _originalBackupPath = value;
        }
    }

    public bool NeedsAutosave => _pendingAutosave || CurrentEdit != _autosavedEdit;

    public EditorSession(World world, WorldOperationCoordinator operations, IUndoStorage storage,
        TilePicker? tilePicker = null, TileMaskSettings? masks = null, BrushSettings? brush = null,
        ToolSettings? tools = null, Func<ISpriteCatalog>? sprites = null)
    {
        World = world;
        Operations = operations;
        TilePicker = tilePicker ?? new();
        MaskSettings = masks ?? new();
        Brush = brush ?? new();
        Tools = tools ?? new(TilePicker, Brush);
        _sprites = sprites;
        UndoManager = new UndoManager(world, storage, NotifyRegion, HistoryChanged)
        {
            EnterHistoryClear = EnterMutation,
            HistoryClearing = PreserveSavePoints
        };
        WorldEditor = new WorldEditor(TilePicker, MaskSettings, world, Selection, UndoManager, NotifyRegion)
        {
            Brush = Brush
        };
        if (!operations.HasWorld) Activate();
        world.PropertyChanging += CheckOwnership;
        world.PropertyChanged += WorldChanged;
        Selection.PropertyChanging += CheckOwnership;
        Selection.PropertyChanged += SelectionChanged;
    }

    public void Activate()
    {
        using var operation = EditorOperation.TryStart(Operations, "Replace world",
            allowReentry: true, publishState: false, allowNoWorld: true);
        if (operation == null) throw new InvalidOperationException(EditorText.Get("scripting_busy"));
        if (Operations.TrySetWorld(World, allowOwnedChange: true) != OperationRejection.None)
            throw new InvalidOperationException(EditorText.Get("scripting_busy"));
    }

    // Immediate edits do not display progress or invalidate a revision just for taking a lease.
    public EditorOperation EnterMutation() =>
        EditorOperation.TryStart(Operations, "Edit", allowReentry: true, publishState: false)
        ?? throw new InvalidOperationException(EditorText.Get("scripting_busy"));

    public void MarkAutosaved()
    {
        using var operation = EnterMutation();
        _autosavedEdit = CurrentEdit;
        _pendingAutosave = false;
    }

    private void CheckOwnership(object? sender, PropertyChangingEventArgs args)
    {
        if (Operations.IsBusy && !Operations.CanMutate)
            throw new InvalidOperationException(EditorText.Get("scripting_busy"));
    }

    private void PreserveSavePoints(bool hasPendingTiles)
    {
        if (hasPendingTiles) throw new InvalidOperationException(EditorText.Get("scripting_busy"));
        // Clearing the timeline changes neither the world nor either saved copy.
        _propertiesChanged |= CurrentEdit != _savedEdit;
        _pendingAutosave |= CurrentEdit != _autosavedEdit;
        _savedEdit = _autosavedEdit = null;
    }

    private void HistoryChanged()
    {
        using var operation = EnterMutation();
        Operations.NotifyMutation(World);
        RefreshModified();
    }

    private void SelectionChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(Selection.Count)) return;
        using var operation = EnterMutation();
        Operations.NotifyMutation(World);
    }

    public void NotifyRegion(int x, int y, int height = 1, int width = 1) =>
        TilesChanged?.Invoke(x, y, height, width);

    public async Task<bool> ReplaceAsync(bool selectionOnly)
    {
        if (MaskSettings.AllMasksOff) return false;
        if (selectionOnly)
        {
            // WorldEditor falls back to the full world when there is no active selection.
            var area = Selection.SelectionArea;
            if (!Selection.IsActive || area.Width <= 0 || area.Height <= 0 ||
                area.Left < 0 || area.Top < 0 || area.Right > World.TilesWide ||
                area.Bottom > World.TilesHigh)
                return false;
        }

        var label = selectionOnly ? EditorText.Get("palette_replace_selection") : EditorText.Get("palette_replace_all");
        using var operation = EditorOperation.TryStart(Operations, label);
        if (operation == null) return false;
        if (!WorldEditor.ReplaceAll(selectionOnly)) return false;
        await UndoManager.SaveUndoAsync(label);
        return true;
    }

    public void DeleteSelection(string label)
    {
        if (!Selection.IsActive) return;
        using var operation = EnterMutation();
        var region = SelectionFootprints.Complete(World, Selection.Region);
        World.ClearArea(Selection.SelectionArea, UndoManager, (x, y) => NotifyRegion(x, y), region);
        UndoManager.SaveUndo(label);
    }

    public ClipboardBuffer CopySelection(RectangleInt32 area, ClipboardFilter? filter = null, SelectionRegion? region = null, bool cut = false)
    {
        Operations.TryAcquire(false, null, out var read, "Copy", allowReentry: true, publishState: false);
        if (read == null) throw new InvalidOperationException(EditorText.Get("scripting_busy"));
        using var lease = read;
        using var scope = lease.Enter();
        if (region == null && Selection.IsActive && area == Selection.SelectionArea) region = Selection.Region;
        // Plain rectangular copies preserve raw frames. Cut must match the cells Delete will remove.
        var shape = !cut && region is { IsRectangle: true } && region.Bounds == area
            ? null : SelectionFootprints.Complete(World, region);
        if (shape is { IsRectangle: true } && shape.Bounds == area) shape = null;
        return filter == null ? ClipboardBuffer.GetSelectionBuffer(World, area, region: shape)
            : ClipboardBuffer.GetSelectionBuffer(World, area, true,
                wallFilter: filter.ExcludeWall, liquidFilter: filter.ExcludeLiquid,
                wireFilter: filter.ExcludeWire, tilePositionFilter: filter.ExcludeTile, region: shape);
    }

    private UndoHistoryEntry? CurrentEdit => UndoManager.CurrentEdit;

    private void RefreshModified() => IsModified = _propertiesChanged || CurrentEdit != _savedEdit;

    private void WorldChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (Operations.PublishedName == null && args.PropertyName != nameof(World.LastSave))
            MarkModified();
    }

    public void MarkModified()
    {
        using var operation = EnterMutation();
        Operations.NotifyMutation(World);
        _pendingAutosave = true;
        _propertiesChanged = true;
        IsModified = true;
    }

    public void MarkSaved(string filePath)
    {
        using var operation = EnterMutation();
        OriginalBackupPath = null;
        FilePath = filePath;
        _propertiesChanged = false;
        _savedEdit = CurrentEdit;
        MarkAutosaved();
        RefreshModified();
    }

    // A history jump can visit the same tile in several entries. Count it only once.
    public int ReplayHistory(int target)
    {
        if (target < 0 || target > UndoManager.History.Count) return 0;
        using var operation = EnterMutation();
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
        World.PropertyChanging -= CheckOwnership;
        World.PropertyChanged -= WorldChanged;
        Selection.PropertyChanging -= CheckOwnership;
        Selection.PropertyChanged -= SelectionChanged;
        WorldEditor.Dispose();
    }
}
