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


public partial class UndoManager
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
