using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using TEdit.Terraria;
using TEdit.Geometry;
using TEdit.ViewModel;
using TEdit.Utility;

namespace TEdit.Editor.Undo;


public partial class UndoManager : ReactiveObject, IUndoManager
{
    private static Timer undoAliveTimer;
    private static string UndoAliveFile;

    static UndoManager()
    {
        Dir = Path.Combine(WorldViewModel.TempPath, "undo", $"undo_{Guid.NewGuid():N}");
        UndoFile = Path.Combine(Dir, "undo_temp_{0}");
        RedoFile = Path.Combine(Dir, "redo_temp_{0}");
        UndoAliveFile = Path.Combine(Dir, "alive.txt");

        try
        {
            if (!Directory.Exists(Dir))
            {
                ErrorLogging.LogInfo($"Creating Undo cache: {Dir}");

                Directory.CreateDirectory(Dir);
                File.Create(UndoAliveFile).Close();
            }
        }
        catch (Exception ex)
        {
            ErrorLogging.LogWarn("Unable to create undo temp folder.");
            ErrorLogging.LogException(ex);
            System.Windows.Forms.MessageBox.Show(string.Format(Properties.Language.error_undo_folder_exit, Dir, ex.Message),
                Properties.Language.error_undo_folder_title, System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Error);
            App.Current.Shutdown();
            return;
        }

        CleanupOldUndoFiles(TimeSpan.FromDays(7), removeLooseFiles: false);

        undoAliveTimer = new Timer(UndoAlive, null, TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(5));
    }

    private static void UndoAlive(object state)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            if (!File.Exists(UndoAliveFile))
                File.Create(UndoAliveFile).Close();
            File.SetLastWriteTimeUtc(UndoAliveFile, DateTime.UtcNow);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ErrorLogging.LogDebug($"Could not refresh the undo cache: {ex.Message}");
        }
    }

    private static bool IsUndoDirAlive(string directory, TimeSpan maxAge)
    {
        string aliveFile = Path.Combine(directory, "alive.txt");

        // A newly created cache can exist before its first heartbeat is written.
        var lastWrite = File.Exists(aliveFile)
            ? File.GetLastWriteTimeUtc(aliveFile)
            : Directory.GetLastWriteTimeUtc(directory);
        return lastWrite >= DateTime.UtcNow.Subtract(maxAge);
    }

    private static void CleanupOldUndoFiles(TimeSpan maxAge, bool removeLooseFiles = true)
    {
        var undoPath = Path.GetDirectoryName(Dir)!;
        try
        {
            var looseFiles = removeLooseFiles ? Directory.GetFiles(undoPath) : Array.Empty<string>();
            foreach (var file in looseFiles)
            {
                ErrorLogging.LogDebug($"Removing old undo file: {file}");
                try
                {
                    File.Delete(file);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Undo temp files may be locked by concurrent operations, swallow the exception
                }
            }

            foreach (var dir in Directory.GetDirectories(undoPath, "undo_*"))
            {
                if (!string.Equals(dir, Dir, StringComparison.OrdinalIgnoreCase) && !IsUndoDirAlive(dir, maxAge))
                {
                    ErrorLogging.LogDebug($"Removing old undo cache: {dir}");
                    try
                    {
                        Directory.Delete(dir, true);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // Directory may be locked by concurrent undo operations; skip and retry next cycle
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ErrorLogging.LogDebug($"Could not clean up old undo caches: {ex.Message}");
        }
    }

    private static readonly string Dir;
    private static readonly string UndoFile;
    private static readonly string RedoFile;

    private readonly World _world;
    private readonly NotifyTileChanged _notifyTileChanged;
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
    public int RedoCount => _history.Count - _currentIndex;
    public bool HasHistory => _history.Count != 0;
    public string CacheDirectory => Dir;



    public string GetUndoFileName()
    {
        return string.Format(UndoFile, _currentEditIndex);
    }

    public UndoManager(
        World world,
        NotifyTileChanged? notifyTileChanged,
        Action undoApplied,
        Func<TimeSpan?>? operationElapsed = null)
    {
        if (!Directory.Exists(Dir))
        {
            Directory.CreateDirectory(Dir);
        }

        _world = world;
        History = new ReadOnlyObservableCollection<UndoHistoryEntry>(_history);
        _buffer = new UndoBuffer(GetUndoFileName(), _world);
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
            var name = string.IsNullOrWhiteSpace(label) ? Properties.Language.history_edit : label;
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

    internal void RecordSelectionChange(Selection selection, SelectionHistoryState before, TimeSpan elapsed)
    {
        var after = SelectionHistoryState.Capture(selection);
        if (before == after || (!before.IsActive && !after.IsActive))
            return;

        var key = after.IsActive ? "history_select" : "history_deselect";
        AppendHistory(Properties.Language.ResourceManager.GetString(key), elapsed,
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

    private void CreateBuffer()
    {
        _editStartedAt = null;
        _buffer?.Dispose();
        _buffer = null;
        Buffer = new UndoBuffer(GetUndoFileName(), _world);
    }

    public CacheCleanupResult ClearHistory()
    {
        TakePendingClose().GetAwaiter().GetResult();
        _buffer?.Dispose();
        _buffer = null;

        var result = FileMaintenance.ClearDirectoryContents(
            Dir,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { UndoAliveFile });

        _currentIndex = 0;
        _currentEditIndex = 0;
        _history.Clear();
        CreateBuffer();
        NotifyHistoryPosition();
        _undoApplied?.Invoke();
        return result;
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

    private void SaveTileToBuffer(UndoBuffer buffer, int x, int y, bool removeEntities = false)
    {
        if (x < 0 || x >= _world.TilesWide || y < 0 || y >= _world.TilesHigh)
            return;

        var curTile = _world.Tiles[x, y];

        bool isModTile = curTile.IsActive && curTile.Type >= WorldConfiguration.TileCount;
        bool isVanillaFramed = curTile.IsActive &&
            curTile.Type < buffer.TileImportance.Length &&
            buffer.TileImportance[curTile.Type];

        if (isVanillaFramed || isModTile)
        {
            // Normal edits capture entities at their anchors. Replay may encounter
            // any part of a sprite first because undo files group identical tiles.
            var anchor = isModTile ? new Vector2Int32(x, y) : _world.GetAnchor(x, y);
            bool isAnchor = anchor.X == x && anchor.Y == y;

            if (isAnchor || removeEntities)
            {
                // Use exact coordinates, not the proximity fallback: once an entity
                // is removed, another tile of its sprite must not find a neighbor.
                // Vanilla frames identify their origin even in modded worlds. Mod
                // sprites have unknown dimensions, so capture them at their registered
                // entity position when that tile is visited.
                var curchest = _world.GetChestAtTile(anchor.X, anchor.Y);
                if (curchest != null && buffer.Chests.All(c => c.X != curchest.X || c.Y != curchest.Y))
                {
                    if (removeEntities) { _world.Chests.Remove(curchest); }
                    var chest = curchest.Copy();
                    buffer.Chests.Add(chest);
                }

                var cursign = _world.GetSignAtTile(anchor.X, anchor.Y);
                if (cursign != null && buffer.Signs.All(s => s.X != cursign.X || s.Y != cursign.Y))
                {
                    if (removeEntities) { _world.Signs.Remove(cursign); }
                    var sign = cursign.Copy();
                    buffer.Signs.Add(sign);
                }

                var curTe = _world.GetTileEntityAtTile(anchor.X, anchor.Y);
                if (curTe != null && buffer.TileEntities.All(te => te.PosX != curTe.PosX || te.PosY != curTe.PosY))
                {
                    if (removeEntities) { _world.TileEntities.Remove(curTe); }
                    var te = curTe.Copy();
                    buffer.TileEntities.Add(te);
                }
            }
        }
        buffer.Add(new Vector2Int32(x, y), curTile);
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
                    _world.TileEntities.Add(TileEntity.CreateForTile(existingLastTile, lastTile.Location.X, lastTile.Location.Y, _world.TileEntities.Count));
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

        var version = _world?.Version ?? WorldConfiguration.CompatibleVersion;

        string undoFileName = string.Format(UndoFile, _currentEditIndex - 1);
        string redoFileName = string.Format(RedoFile, _currentEditIndex);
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
            using (var stream = new FileStream(undoFileName, FileMode.Open))
            using (BinaryReader br = new BinaryReader(stream, System.Text.Encoding.UTF8, false))
            {
                foreach (var undoTile in UndoBuffer.ReadUndoTilesFromStream(br, _world.TileFrameImportant))
                {
                    Vector2Int32 pixel = undoTile.Location;
                    SaveTileToBuffer(redo, pixel.X, pixel.Y, true);
                    _world.Tiles[pixel.X, pixel.Y] = (Tile)undoTile.Tile;
                    changedTiles.Add(pixel);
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
        catch
        {
            redo.Dispose();
            throw;
        }
        QueueBufferClose(redo);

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

        var version = _world?.Version ?? WorldConfiguration.CompatibleVersion;

        string redoFileName = string.Format(RedoFile, _currentEditIndex + 1);

        if (!File.Exists(redoFileName))
        {
            return Array.Empty<Vector2Int32>();
        }

        Debug.WriteLine($"Opening redo file for redo: {Path.GetFileNameWithoutExtension(redoFileName)}");
        var changedTiles = new List<Vector2Int32>();

        using (var stream = new FileStream(redoFileName, FileMode.Open))
        using (BinaryReader br = new BinaryReader(stream))
        {
            foreach (var undoTile in UndoBuffer.ReadUndoTilesFromStream(br, _world.TileFrameImportant))
            {
                // Capture and remove entities together, even when tile grouping
                // replays a non-anchor tile before its anchor.
                SaveTileToBuffer(Buffer, undoTile.Location.X, undoTile.Location.Y, true);
                _world.Tiles[undoTile.Location.X, undoTile.Location.Y] = (Tile)undoTile.Tile;
                changedTiles.Add(undoTile.Location);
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

        CommitBuffer(label: null, replaying: true);

        return changedTiles;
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

    #region Destructor to cleanup files
    private bool disposed = false;
    //Implement IDisposable.
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (!disposed)
        {
            if (disposing)
            {
                try
                {
                    // The next world can reuse this process's undo paths.
                    TakePendingClose().GetAwaiter().GetResult();
                }
                catch (Exception ex)
                {
                    ErrorLogging.LogException(ex);
                }
                finally
                {
                    _buffer?.Dispose();
                    _buffer = null;
                }
            }
            // Free your own state (unmanaged objects).
            // Set large fields to null.




            CleanupOldUndoFiles(TimeSpan.FromMinutes(20));
            disposed = true;
        }
    }

    ~UndoManager()
    {
        Dispose(false);
    }

    #endregion
}
