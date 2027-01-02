using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using TEdit.Terraria;
using TEdit.Geometry;
using TEdit.Utility;

namespace TEdit.Editor.Undo;


public partial class UndoManager : ReactiveObject, IUndoManager
{
    private readonly World _world;
    private readonly IUndoStorage _storage;
    private bool _disposed;
    private readonly NotifyTileChanged? _notifyTileChanged;
    private readonly Action _undoApplied;
    private readonly Func<TimeSpan?>? _operationElapsed;
    private long? _editStartedAt;

    [Reactive]
    private UndoBuffer _buffer;

    private readonly ObservableCollection<UndoHistoryEntry> _history = new();
    private int _currentIndex;
    // Selection entries share the timeline but do not use a numbered tile buffer.
    private int _currentEditIndex;
    private Task _pendingClose = Task.CompletedTask;

    public ReadOnlyObservableCollection<UndoHistoryEntry> History { get; }
    public int CurrentIndex => _currentIndex;
    public int CurrentEditIndex => _currentEditIndex;
    // Compare this entry, not its index: an edit after undo reuses the index of the step it replaces.
    public UndoHistoryEntry? CurrentEdit
    {
        get
        {
            for (int i = _currentIndex - 1; i >= 0; i--)
                if (_history[i].Selection == null) return _history[i];
            return null;
        }
    }
    public int RedoCount => _history.Count - _currentIndex;
    public bool HasHistory => _history.Count != 0;
    public string CacheDirectory => _storage.CacheDirectory;

    public string GetUndoFileName() => _storage.UndoPath(_currentEditIndex);

    public UndoManager(
        World world,
        IUndoStorage storage,
        NotifyTileChanged? notifyTileChanged,
        Action undoApplied,
        Func<TimeSpan?>? operationElapsed = null)
    {
        _storage = storage;
        _world = world;
        History = new ReadOnlyObservableCollection<UndoHistoryEntry>(_history);
        Buffer = new UndoBuffer(GetUndoFileName(), _world);
        _notifyTileChanged = notifyTileChanged;
        _undoApplied = undoApplied;
        _operationElapsed = operationElapsed;
    }

    public void SaveUndo(string? label = null) => CommitBuffer(label, replaying: false);

    private void CommitBuffer(string? label, bool replaying)
    {
        if (_buffer == null || _buffer.IsEmpty) return;

        ValidateAndRemoveChests();
        if (!replaying)
        {
            var name = string.IsNullOrWhiteSpace(label) ? EditorText.Get("history_edit") : label;
            var elapsed = _operationElapsed?.Invoke() ??
                (_editStartedAt is long start ? Stopwatch.GetElapsedTime(start) : TimeSpan.Zero);
            AppendHistory(name, elapsed);
        }

        _currentEditIndex++;
        SetHistoryPosition(_currentIndex + 1);
        QueueBufferClose(_buffer);
        _editStartedAt = null;
        Buffer = new UndoBuffer(GetUndoFileName(), _world);
        NotifyHistoryPosition();
        _undoApplied?.Invoke();
    }

    public void RecordSelectionChange(Selection selection, SelectionHistoryState before, TimeSpan elapsed, string? label = null)
    {
        var after = SelectionHistoryState.Capture(selection);
        if (before == after || (!before.IsActive && !after.IsActive) ||
            (before.IsActive && after.IsActive && before.Shape != null && after.Shape != null &&
             before.Shape.SameCells(after.Shape)))
            return;

        var key = after.IsActive ? "history_select" : "history_deselect";
        AppendHistory(label ?? EditorText.Get(key), elapsed,
            new SelectionHistoryChange(selection, before, after));
        SetHistoryPosition(_currentIndex + 1);
        NotifyHistoryPosition();
    }

    private void AppendHistory(string label, TimeSpan elapsed, SelectionHistoryChange? selection = null)
    {
        while (_history.Count > _currentIndex)
            _history.RemoveAt(_history.Count - 1);
        _history.Add(new UndoHistoryEntry(_currentIndex + 1, label, elapsed, selection));
    }

    private void SetHistoryPosition(int index)
    {
        if (_currentIndex > 0)
        {
            _history[_currentIndex - 1].State = index < _currentIndex
                ? UndoHistoryState.Undone
                : UndoHistoryState.Applied;
        }

        _currentIndex = index;
        if (index > 0)
            _history[index - 1].State = UndoHistoryState.Current;
    }

    private void NotifyHistoryPosition()
    {
        this.RaisePropertyChanged(nameof(CurrentIndex));
        this.RaisePropertyChanged(nameof(CurrentEditIndex));
        this.RaisePropertyChanged(nameof(RedoCount));
        this.RaisePropertyChanged(nameof(HasHistory));
    }

    private void QueueBufferClose(UndoBuffer buffer)
    {
        var close = CloseBufferAsync(buffer);
        _pendingClose = _pendingClose.IsCompletedSuccessfully
            ? close
            : Task.WhenAll(_pendingClose, close);
    }

    private static async Task CloseBufferAsync(UndoBuffer buffer)
    {
        try
        {
            await buffer.CloseAsync().ConfigureAwait(false);
        }
        finally
        {
            buffer.Dispose();
        }
    }

    // Replay and cache cleanup may reuse frame paths after an edit is committed.
    private Task TakePendingClose()
    {
        var pending = _pendingClose;
        _pendingClose = Task.CompletedTask;
        return pending;
    }

    // Capture the previous edit before undo, redo or disposal can reuse its file.
    public Task<byte[]> SnapshotEntryAsync(int previousEditIndex)
    {
        string path = _currentEditIndex > previousEditIndex
            ? _storage.UndoPath(previousEditIndex)
            : _storage.RedoPath(previousEditIndex);
        var snapshot = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingClose = CaptureAsync(_pendingClose);
        return snapshot.Task;

        async Task CaptureAsync(Task writer)
        {
            try
            {
                await writer.ConfigureAwait(false);
                snapshot.SetResult(OperatingSystem.IsBrowser()
                    ? File.ReadAllBytes(path)
                    : await File.ReadAllBytesAsync(path).ConfigureAwait(false));
            }
            catch (Exception error)
            {
                // A read failure belongs to the recorder. A write failure also invalidates history.
                snapshot.SetException(error);
                if (!writer.IsCompletedSuccessfully) throw;
            }
        }
    }

    internal Func<IDisposable>? EnterHistoryClear { get; init; }
    internal Action<bool>? HistoryClearing { get; init; }

    public CacheCleanupResult ClearHistory()
    {
        using var operation = EnterHistoryClear?.Invoke();
        HistoryClearing?.Invoke(_buffer is { IsEmpty: false });
        try
        {
            try { TakePendingClose().GetAwaiter().GetResult(); }
            finally { _buffer?.Dispose(); }
            return _storage.Clear();
        }
        finally
        {
            // A partial cleanup invalidates the timeline even when deletion throws.
            _currentIndex = 0;
            _currentEditIndex = 0;
            Buffer = null;
            _history.Clear();
            // SaveTile opens the next buffer lazily, even if storage is unavailable now.
            _editStartedAt = null;
            NotifyHistoryPosition();
            _undoApplied?.Invoke();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            TakePendingClose().GetAwaiter().GetResult();
        }
        catch (Exception error)
        {
            _storage.ReportError(error);
        }
        finally
        {
            try { _buffer?.Dispose(); }
            finally
            {
                try { _storage.Dispose(); }
                finally { Buffer = null; }
            }
        }
    }

    private void CreateBuffer()
    {
        _editStartedAt = null;
        _buffer?.Dispose();
        // Publish one replacement, or clear the disposed buffer if opening the file fails.
        UndoBuffer next = null;
        try
        {
            next = new UndoBuffer(GetUndoFileName(), _world);
        }
        finally
        {
            Buffer = next;
        }
    }

    public void SaveTile(Vector2Int32 p)
    {
        SaveTile(p.X, p.Y);
    }
    public void SaveTile(int x, int y, bool removeEntities = false)
    {
        if (_buffer == null) { CreateBuffer(); }
        if (_editStartedAt == null && x >= 0 && x < _world.TilesWide && y >= 0 && y < _world.TilesHigh)
            _editStartedAt = Stopwatch.GetTimestamp();

        ValidateAndRemoveChests();
        SaveTileToBuffer(Buffer, x, y, removeEntities);
    }

    // A cancelled operation restores its current buffer without recording a redo.
    private void SaveTileToBuffer(UndoBuffer? buffer, int x, int y, bool removeEntities = false, bool replay = false)
    {
        if (x < 0 || x >= _world.TilesWide || y < 0 || y >= _world.TilesHigh)
            return;

        var curTile = _world.Tiles[x, y];

        bool isModTile = curTile.IsActive && curTile.Type >= WorldConfiguration.TileCount;
        var importance = _world.TileFrameImportant ?? WorldConfiguration.SettingsTileFrameImportant;
        bool isVanillaFramed = curTile.IsActive && curTile.Type < importance.Length && importance[curTile.Type];

        if (isVanillaFramed || isModTile)
        {
            // Replay only owns metadata for an anchor in its tile stream. A wall edit
            // can touch a single non-anchor tile and have no matching entity record.
            var anchor = isModTile ? new Vector2Int32(x, y) : _world.GetAnchor(x, y);
            bool isAnchor = anchor.X == x && anchor.Y == y;

            if (isAnchor || (removeEntities && !replay))
            {
                // Use exact coordinates, not the proximity fallback: once an entity
                // is removed, another tile of its sprite must not find a neighbor.
                // Vanilla frames identify their origin even in modded worlds. Mod
                // sprites have unknown dimensions, so capture them at their registered
                // entity position when that tile is visited.
                var curchest = _world.GetChestAtTile(anchor.X, anchor.Y);
                if (curchest != null && (buffer == null || buffer.Chests.All(c => c.X != curchest.X || c.Y != curchest.Y)))
                {
                    if (removeEntities) { _world.Chests.Remove(curchest); }
                    buffer?.Chests.Add(curchest.Copy());
                }

                var cursign = _world.GetSignAtTile(anchor.X, anchor.Y);
                if (cursign != null && (buffer == null || buffer.Signs.All(s => s.X != cursign.X || s.Y != cursign.Y)))
                {
                    if (removeEntities) { _world.Signs.Remove(cursign); }
                    buffer?.Signs.Add(cursign.Copy());
                }

                var curTe = _world.GetTileEntityAtTile(anchor.X, anchor.Y);
                if (curTe != null && (buffer == null || buffer.TileEntities.All(te => te.PosX != curTe.PosX || te.PosY != curTe.PosY)))
                {
                    if (removeEntities) { _world.TileEntities.Remove(curTe); }
                    if (buffer != null)
                    {
                        var copy = curTe.Copy();
                        copy.Id = curTe.Id;
                        buffer.TileEntities.Add(copy);
                    }
                }
            }
        }
        buffer?.Add(new Vector2Int32(x, y), curTile);
    }

    private void ValidateAndRemoveChests()
    {
        if (Buffer == null || Buffer.LastTile == null)
            return;

        var lastTile = Buffer.LastTile;

        // Fast path: skip all entity validation if neither the saved tile
        // nor the current world tile at that location is a chest, sign, or entity.
        // This avoids the expensive IsAnchor/GetAnchor/FirstOrDefault calls
        // for the vast majority of tiles during brush painting.
        bool savedIsEntity = lastTile.Tile.IsActive &&
            (lastTile.Tile.IsChest() || lastTile.Tile.IsSign() || lastTile.Tile.IsTileEntity());

        var existingLastTile = _world.Tiles[lastTile.Location.X, lastTile.Location.Y];
        bool currentIsEntity = existingLastTile.IsActive &&
            (existingLastTile.IsChest() || existingLastTile.IsSign() || existingLastTile.IsTileEntity());

        if (!savedIsEntity && !currentIsEntity) return;

        // Remove orphaned container entries (tile changed or cleared)
        _world.RemoveOrphanedContainerAt(lastTile.Location.X, lastTile.Location.Y);

        // Add new container entries for newly placed container tiles
        if (_world.IsAnchor(lastTile.Location.X, lastTile.Location.Y))
        {
            if (existingLastTile.IsChest())
            {
                var curchest = _world.GetChestAtTile(lastTile.Location.X, lastTile.Location.Y);
                if (curchest == null)
                {
                    _world.Chests.Add(new Chest(lastTile.Location.X, lastTile.Location.Y));
                }
            }
            else if (existingLastTile.IsSign())
            {
                var cursign = _world.GetSignAtTile(lastTile.Location.X, lastTile.Location.Y);
                if (cursign == null)
                {
                    _world.Signs.Add(new Sign(lastTile.Location.X, lastTile.Location.Y, string.Empty));
                }
            }
            else if (existingLastTile.IsTileEntity())
            {
                var curTe = _world.GetTileEntityAtTile(lastTile.Location.X, lastTile.Location.Y);
                if (curTe == null)
                {
                    var entity = TileEntity.CreateForTile(existingLastTile, lastTile.Location.X, lastTile.Location.Y, 0);
                    TileEntity.PlaceEntity(entity, _world);
                }
            }
        }
    }

    public IReadOnlyList<Vector2Int32> Undo()
    {
        TakePendingClose().GetAwaiter().GetResult();
        return UndoCore();
    }

    private IReadOnlyList<Vector2Int32> UndoCore()
    {
        if (_currentIndex <= 0)
            return Array.Empty<Vector2Int32>();

        if (_history[_currentIndex - 1].Selection is { } selection)
        {
            selection.Before.Apply(selection.Target);
            SetHistoryPosition(_currentIndex - 1);
            NotifyHistoryPosition();
            return Array.Empty<Vector2Int32>();
        }

        string undoFileName = _storage.UndoPath(_currentEditIndex - 1);
        string redoFileName = _storage.RedoPath(_currentEditIndex);
        Debug.WriteLine($"Opening undo file for undo: {Path.GetFileNameWithoutExtension(undoFileName)}");
        var changedTiles = new List<Vector2Int32>();

        if (!File.Exists(undoFileName))
        {
            Debug.WriteLine($"Undo file missing, skipping: {undoFileName}");
            _currentEditIndex--;
            SetHistoryPosition(_currentIndex - 1);
            CreateBuffer();
            NotifyHistoryPosition();
            return changedTiles;
        }

        var redo = new UndoBuffer(redoFileName, _world);
        try
        {
            ReplayBuffer(undoFileName, redo, changedTiles);
        }
        catch
        {
            redo.Dispose();
            throw;
        }
        QueueBufferClose(redo);
        if (_history[_currentIndex - 1].PasteSelection is { } paste) paste.Before.Apply(paste.Target);

        _currentEditIndex--;
        SetHistoryPosition(_currentIndex - 1);
        CreateBuffer();
        NotifyHistoryPosition();
        _undoApplied?.Invoke();

        return changedTiles;
    }



    public IReadOnlyList<Vector2Int32> Redo()
    {
        TakePendingClose().GetAwaiter().GetResult();
        return RedoCore();
    }

    private IReadOnlyList<Vector2Int32> RedoCore()
    {
        if (_currentIndex >= _history.Count)
            return Array.Empty<Vector2Int32>();

        if (_history[_currentIndex].Selection is { } selection)
        {
            selection.After.Apply(selection.Target);
            SetHistoryPosition(_currentIndex + 1);
            NotifyHistoryPosition();
            return Array.Empty<Vector2Int32>();
        }

        string redoFileName = _storage.RedoPath(_currentEditIndex + 1);

        if (!File.Exists(redoFileName))
        {
            return Array.Empty<Vector2Int32>();
        }

        Debug.WriteLine($"Opening redo file for redo: {Path.GetFileNameWithoutExtension(redoFileName)}");
        var changedTiles = new List<Vector2Int32>();

        ReplayBuffer(redoFileName, Buffer, changedTiles);
        if (_history[_currentIndex].PasteSelection is { } paste) paste.After.Apply(paste.Target);
        CommitBuffer(label: null, replaying: true);

        return changedTiles;
    }

    /// <summary>
    /// Restore only uncommitted tiles. Do not append a history row or overwrite
    /// the redo file at the current position. The caller invalidates the view.
    /// </summary>
    public async Task RollbackPendingAsync()
    {
        if (_buffer == null || _buffer.IsEmpty) return;
        await TakePendingClose();
        ValidateAndRemoveChests();
        await CloseBufferAsync(_buffer);
        ReplayBuffer(GetUndoFileName(), inverse: null, changedTiles: null);
        CreateBuffer();
    }

    private void ReplayBuffer(string path, UndoBuffer? inverse, List<Vector2Int32>? changedTiles)
    {
        var version = _world.Version;
        using (var stream = File.OpenRead(path))
        using (BinaryReader br = new BinaryReader(stream))
        {
            foreach (var undoTile in UndoBuffer.ReadUndoTilesFromStream(br, _world.TileFrameImportant))
            {
                SaveTileToBuffer(inverse, undoTile.Location.X, undoTile.Location.Y, removeEntities: true, replay: true);
                _world.Tiles[undoTile.Location.X, undoTile.Location.Y] = (Tile)undoTile.Tile;
                changedTiles?.Add(undoTile.Location);
            }
            var loadedChests = World.LoadChestData(br, version).ToList();
            foreach (var chest in loadedChests) { _world.Chests.Add(chest); }
            foreach (var sign in World.LoadSignData(br))
            {
                _world.Signs.Add(sign);
            }
            var loadedEntities = World.LoadTileEntityData(br, version).ToList();
            foreach (var te in loadedEntities) { _world.TileEntities.Add(te); }
            ModDataSerializer.LoadModPayload(br, loadedChests, loadedEntities,
                out var modTiles, out var modWalls, _world.TwldData);

            // Apply mod tile/wall overlay from NBT (restores mod identity stripped by vanilla serializer)
            ModDataSerializer.ApplyOverlays(_world.Tiles, _world.TilesWide, _world.TilesHigh,
                modTiles, modWalls);
        }
    }

    #region IUndoManager

    public void SaveTile(World world, Vector2Int32 location, bool removeEntities = false) =>
        SaveTile(location.X, location.Y, removeEntities);

    public void SaveTile(World world, int x, int y, bool removeEntities = false) =>
        SaveTile(x, y, removeEntities);

    public Task SaveUndoAsync() => SaveUndoAsync(null);

    public Task SaveUndoAsync(string? label)
    {
        SaveUndo(label);
        return _pendingClose;
    }

    public async Task<IReadOnlyList<Vector2Int32>> UndoAsync(World world)
    {
        await TakePendingClose();
        return UndoCore();
    }

    public async Task<IReadOnlyList<Vector2Int32>> RedoAsync(World world)
    {
        await TakePendingClose();
        return RedoCore();
    }

    public Task StartUndoAsync() => Task.CompletedTask;

    #endregion

}
