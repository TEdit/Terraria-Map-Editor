using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using TEdit.Common;
using TEdit.Terraria.IO;
using TEdit.Terraria.TModLoader;
using TEdit.ViewModel;

namespace TEdit.Utility;

public readonly record struct CacheStats(int FileCount, long Bytes);

public readonly record struct CacheCleanupResult(int DeletedFileCount, long FreedBytes, int FailedFileCount)
{
    public static CacheCleanupResult operator +(CacheCleanupResult left, CacheCleanupResult right) =>
        new(left.DeletedFileCount + right.DeletedFileCount,
            left.FreedBytes + right.FreedBytes,
            left.FailedFileCount + right.FailedFileCount);
}

public static class FileMaintenance
{
    /// <summary>
    /// Strips backup extensions (.TEdit, .bak, .autosave, .tmp) iteratively until a .wld file remains.
    /// </summary>
    public static string NormalizeWorldFilePath(string filename) =>
        FilePathUtility.NormalizeWorldFilePath(filename);

    /// <summary>
    /// Returns true if the file has a backup extension (.TEdit, .bak, .autosave, .tmp).
    /// </summary>
    public static bool IsBackupFile(string filename) =>
        FilePathUtility.IsBackupFile(filename);

    public static void CleanupOldAutosaves()
    {
        try
        {
            string autosavePath = WorldViewModel.AutoSavePath;
            if (!Directory.Exists(autosavePath))
                return;

            // Also clean up legacy autosaves from the root TEdit folder
            CleanupLegacyAutosaves();

            var autosaveFiles = Directory.GetFiles(autosavePath, "*.autosave*")
                .Where(f => f.EndsWith(".autosave", StringComparison.OrdinalIgnoreCase) ||
                           f.EndsWith(".autosave.tmp", StringComparison.OrdinalIgnoreCase))
                .ToList();

            int totalAutosaveCount = autosaveFiles.Count;
            long totalAutosaveSize = autosaveFiles.Sum(f => new FileInfo(f).Length);

            ErrorLogging.LogInfo($"Autosave cleanup: Found {totalAutosaveCount} autosave files using {FormatFileSize(totalAutosaveSize)}");

            var groupedFiles = autosaveFiles
                .GroupBy(f =>
                {
                    string filename = Path.GetFileName(f);
                    int idx = filename.IndexOf(".autosave", StringComparison.OrdinalIgnoreCase);
                    return idx >= 0 ? filename.Substring(0, idx) : filename;
                });

            int deletedCount = 0;
            long deletedSize = 0;

            foreach (var group in groupedFiles)
            {
                var sortedFiles = group.OrderByDescending(f => File.GetLastWriteTimeUtc(f)).ToList();
                var keepFile = sortedFiles.FirstOrDefault(f => f.EndsWith(".autosave", StringComparison.OrdinalIgnoreCase));

                foreach (var file in sortedFiles)
                {
                    if (file != keepFile)
                    {
                        try
                        {
                            long fileSize = new FileInfo(file).Length;
                            File.Delete(file);
                            deletedCount++;
                            deletedSize += fileSize;
                            ErrorLogging.LogDebug($"Deleted old autosave: {Path.GetFileName(file)} ({FormatFileSize(fileSize)})");
                        }
                        catch
                        {
                            // Ignore errors deleting individual files
                        }
                    }
                }
            }

            if (deletedCount > 0)
            {
                ErrorLogging.LogInfo($"Autosave cleanup complete: Deleted {deletedCount} old autosave files, freed {FormatFileSize(deletedSize)}");
            }
            else
            {
                ErrorLogging.LogInfo("Autosave cleanup complete: No old autosave files to delete");
            }
        }
        catch (Exception ex)
        {
            ErrorLogging.LogException(ex);
        }
    }

    /// <summary>
    /// Cleans up old world backups in the backup directory, keeping only the newest N.
    /// Looks for files matching pattern: WorldBaseName.YYYYMMDDHHMMSS.wld
    /// </summary>
    public static void CleanupOldWorldBackups(string worldBaseName, string backupPath, int maxBackups)
    {
        try
        {
            if (!Directory.Exists(backupPath))
                return;

            var backupFiles = Directory.GetFiles(backupPath, worldBaseName + ".*.wld")
                .Where(f =>
                {
                    string name = Path.GetFileNameWithoutExtension(f);
                    string prefix = worldBaseName + ".";
                    if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        return false;
                    string timestamp = name.Substring(prefix.Length);
                    return timestamp.Length == 14 && timestamp.All(char.IsDigit);
                })
                .OrderByDescending(f => Path.GetFileNameWithoutExtension(f))
                .ToList();

            if (backupFiles.Count <= maxBackups)
                return;

            var toDelete = backupFiles.Skip(maxBackups).ToList();

            int deletedCount = 0;
            long deletedSize = 0;

            foreach (var file in toDelete)
            {
                try
                {
                    long fileSize = new FileInfo(file).Length;
                    File.Delete(file);
                    File.Delete(TwldFile.PairedSidecarPath(file));
                    deletedCount++;
                    deletedSize += fileSize;
                    ErrorLogging.LogDebug($"Deleted old backup: {Path.GetFileName(file)} ({FormatFileSize(fileSize)})");
                }
                catch
                {
                    // Ignore errors deleting individual files
                }
            }

            if (deletedCount > 0)
            {
                ErrorLogging.LogInfo($"Backup cleanup complete: Deleted {deletedCount} old backup(s) for {worldBaseName}, freed {FormatFileSize(deletedSize)}");
            }
        }
        catch (Exception ex)
        {
            ErrorLogging.LogException(ex);
        }
    }

    /// <summary>
    /// Copies a world, with its .twld sidecar, to the backup directory as WorldBaseName.YYYYMMDDHHMMSS.wld.
    /// Two different backups never share a time: the later one uses the next free second.
    /// </summary>
    public static string StoreBackup(string source, string worldBaseName, DateTime time, string backupPath)
    {
        Directory.CreateDirectory(backupPath);
        bool paired = HasOwnSidecar(source);
        for (; ; time = time.AddSeconds(1))
        {
            string destination = Path.Combine(backupPath, $"{worldBaseName}.{time:yyyyMMddHHmmss}.wld");
            if (!File.Exists(destination) && !File.Exists(TwldFile.PairedSidecarPath(destination)))
            {
                if (paired) WorldFiles.Copy(source, destination);
                else File.Copy(source, destination);
                return destination;
            }
            if (SameContent(source, destination) && SameContent(
                paired ? TwldFile.PairedSidecarPath(source) : null, TwldFile.PairedSidecarPath(destination)))
                return destination;
        }
    }

    // Only these names pair with a sidecar. For any other, such as A.TEdit or A.world.TEdit, the sidecar
    // path names a file of the desktop world A.wld.
    private static bool HasOwnSidecar(string path) =>
        path.EndsWith(".wld", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".wld.TEdit", StringComparison.OrdinalIgnoreCase);

    private static bool SameContent(string? left, string right)
    {
        if (!File.Exists(left) || !File.Exists(right)) return !File.Exists(left) && !File.Exists(right);
        if (new FileInfo(left).Length != new FileInfo(right).Length) return false;
        using var a = File.OpenRead(left);
        using var b = File.OpenRead(right);
        return SHA256.HashData(a).AsSpan().SequenceEqual(SHA256.HashData(b));
    }

    /// <summary>
    /// Migrates legacy .TEdit backup files from next to world files into the centralized backup directory.
    /// </summary>
    public static void MigrateLegacyTEditBackups(string worldsPath, string backupPath)
    {
        try
        {
            if (!Directory.Exists(worldsPath))
                return;

            if (!Directory.Exists(backupPath))
                Directory.CreateDirectory(backupPath);

            // A sidecar backup moves with its world. On its own it must never become a .wld file.
            var legacyFiles = Directory.GetFiles(worldsPath, "*.TEdit", SearchOption.TopDirectoryOnly)
                .Where(file => !NormalizeWorldFilePath(file).EndsWith(".twld", StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (legacyFiles.Count == 0)
                return;

            ErrorLogging.LogInfo($"Migrating {legacyFiles.Count} legacy .TEdit backup(s) to {backupPath}");

            int migratedCount = 0;
            foreach (var legacyFile in legacyFiles)
            {
                try
                {
                    string fileName = Path.GetFileName(legacyFile);
                    // Strip all backup extensions to get the world base name
                    string worldBaseName = Path.GetFileNameWithoutExtension(NormalizeWorldFilePath(fileName));

                    // Use file modification time for the timestamp
                    var modTime = File.GetLastWriteTimeUtc(legacyFile);
                    string destPath = StoreBackup(legacyFile, worldBaseName, modTime, backupPath);
                    File.Delete(legacyFile);
                    if (HasOwnSidecar(legacyFile)) File.Delete(TwldFile.PairedSidecarPath(legacyFile));
                    ErrorLogging.LogDebug($"Migrated legacy backup: {fileName} -> {Path.GetFileName(destPath)}");
                    migratedCount++;
                }
                catch (Exception ex)
                {
                    ErrorLogging.LogWarn($"Failed to migrate {Path.GetFileName(legacyFile)}: {ex.Message}");
                }
            }

            ErrorLogging.LogInfo($"Legacy backup migration complete: {migratedCount} file(s) processed");
        }
        catch (Exception ex)
        {
            ErrorLogging.LogException(ex);
        }
    }

    public static void LogWorldBackupFiles()
    {
        try
        {
            string worldsPath = DependencyChecker.PathToWorlds;
            if (!Directory.Exists(worldsPath))
                return;

            var backupFiles = Directory.GetFiles(worldsPath, "*.TEdit", SearchOption.TopDirectoryOnly).ToList();

            int totalBackupCount = backupFiles.Count;
            long totalBackupSize = backupFiles.Sum(f => new FileInfo(f).Length);

            if (totalBackupCount > 0)
            {
                ErrorLogging.LogInfo($"Found {totalBackupCount} .TEdit backup files using {FormatFileSize(totalBackupSize)}");
            }
            else
            {
                ErrorLogging.LogInfo("No .TEdit backup files found");
            }
        }
        catch (Exception ex)
        {
            ErrorLogging.LogException(ex);
        }
    }

    private static void CleanupLegacyAutosaves()
    {
        try
        {
            string tempPath = WorldViewModel.TempPath;
            if (!Directory.Exists(tempPath))
                return;

            var legacyFiles = Directory.GetFiles(tempPath, "*.autosave*")
                .Where(f => f.EndsWith(".autosave", StringComparison.OrdinalIgnoreCase) ||
                           f.EndsWith(".autosave.tmp", StringComparison.OrdinalIgnoreCase))
                .ToList();

            foreach (var file in legacyFiles)
            {
                try
                {
                    File.Delete(file);
                    ErrorLogging.LogDebug($"Deleted legacy autosave from root folder: {Path.GetFileName(file)}");
                }
                catch
                {
                    // Ignore errors deleting individual files
                }
            }
        }
        catch (Exception ex)
        {
            ErrorLogging.LogException(ex);
        }
    }

    public static CacheStats GetTEditCacheStats()
    {
        var paths = new[]
        {
            WorldViewModel.BackupPath,
            WorldViewModel.AutoSavePath,
            Path.Combine(WorldViewModel.TempPath, "undo")
        };

        int fileCount = 0;
        long bytes = 0;
        foreach (var path in paths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(path)) continue;

            try
            {
                foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                {
                    try
                    {
                        fileCount++;
                        bytes += new FileInfo(file).Length;
                    }
                    catch
                    {
                        // A cache file may disappear while statistics are collected.
                    }
                }
            }
            catch (Exception ex)
            {
                ErrorLogging.LogWarn($"Unable to inspect cache directory {path}: {ex.Message}");
            }
        }

        return new CacheStats(fileCount, bytes);
    }

    public static CacheCleanupResult ClearBackupAndAutosaveCaches() =>
        ClearDirectoryContents(WorldViewModel.BackupPath) +
        ClearDirectoryContents(WorldViewModel.AutoSavePath);

    public static CacheCleanupResult ClearStaleUndoCaches(string activeUndoDirectory = null)
    {
        string undoRoot = Path.Combine(WorldViewModel.TempPath, "undo");
        if (!Directory.Exists(undoRoot)) return default;

        string activePath = string.IsNullOrWhiteSpace(activeUndoDirectory)
            ? null
            : Path.GetFullPath(activeUndoDirectory);
        CacheCleanupResult result = default;

        foreach (var file in Directory.GetFiles(undoRoot, "*", SearchOption.TopDirectoryOnly))
            result += DeleteCacheFile(file);

        foreach (var directory in Directory.GetDirectories(undoRoot, "*", SearchOption.TopDirectoryOnly))
        {
            if (activePath != null &&
                string.Equals(Path.GetFullPath(directory), activePath, StringComparison.OrdinalIgnoreCase))
                continue;

            result += ClearDirectoryContents(directory);
            try
            {
                Directory.Delete(directory, false);
            }
            catch (DirectoryNotFoundException)
            {
            }
            catch (Exception ex)
            {
                ErrorLogging.LogWarn($"Unable to remove undo cache directory {directory}: {ex.Message}");
            }
        }

        return result;
    }

    public static CacheCleanupResult ClearDirectoryContents(
        string directory,
        IReadOnlySet<string> excludedFiles = null)
    {
        if (!Directory.Exists(directory)) return default;

        var exclusions = excludedFiles == null
            ? null
            : new HashSet<string>(excludedFiles.Select(Path.GetFullPath), StringComparer.OrdinalIgnoreCase);
        CacheCleanupResult result = default;

        foreach (var file in Directory.GetFiles(directory, "*", SearchOption.AllDirectories))
        {
            if (exclusions?.Contains(Path.GetFullPath(file)) == true) continue;
            result += DeleteCacheFile(file);
        }

        foreach (var child in Directory.GetDirectories(directory, "*", SearchOption.AllDirectories)
                     .OrderByDescending(path => path.Length))
        {
            try
            {
                if (!Directory.EnumerateFileSystemEntries(child).Any())
                    Directory.Delete(child, false);
            }
            catch (Exception ex)
            {
                ErrorLogging.LogWarn($"Unable to remove empty cache directory {child}: {ex.Message}");
            }
        }

        return result;
    }

    private static CacheCleanupResult DeleteCacheFile(string file)
    {
        try
        {
            long size = new FileInfo(file).Length;
            File.Delete(file);
            return new CacheCleanupResult(1, size, 0);
        }
        catch (FileNotFoundException)
        {
            return default;
        }
        catch (Exception ex)
        {
            ErrorLogging.LogWarn($"Unable to delete cache file {file}: {ex.Message}");
            return new CacheCleanupResult(0, 0, 1);
        }
    }

    public static string FormatFileSize(long bytes) =>
        FilePathUtility.FormatFileSize(bytes);
}
