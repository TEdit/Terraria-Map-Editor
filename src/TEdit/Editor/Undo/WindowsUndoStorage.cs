using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using TEdit.Utility;
using TEdit.ViewModel;

namespace TEdit.Editor.Undo;

internal sealed class WindowsUndoStorage : IUndoStorage
{
    // WPF reuses one cache and heartbeat across successive worlds in this process.
    private static readonly Timer undoAliveTimer;
    private static readonly string Dir;
    public string CacheDirectory => Dir;
    private static readonly string UndoAliveFile;

    static WindowsUndoStorage()
    {
        Dir = Path.Combine(WorldViewModel.TempPath, "undo", $"undo_{Guid.NewGuid():N}");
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

    public CacheCleanupResult Clear() => FileMaintenance.ClearDirectoryContents(
        Dir, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { UndoAliveFile });

    public void ReportError(Exception error) => ErrorLogging.LogException(error);

    public void Dispose()
    {
        CleanupOldUndoFiles(TimeSpan.FromMinutes(20));
    }
}
