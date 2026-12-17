using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using TEdit.Terraria.IO;
using TEdit.Terraria.TModLoader;
using System.Threading.Tasks;
using TEdit.Terraria;
using TEdit5.ViewModels;

namespace TEdit5.Services;

public sealed record SaveTarget(int Version, bool PreserveAll, bool WinPhone = false);

public sealed class RecoverableWorldException(World world, Exception error) : IOException(error.Message, error)
{
    public World World { get; } = world;
}

public interface IDocumentService
{
    ObservableCollection<DocumentViewModel> Documents { get; }
    Task<World> OpenAsync(string path, IProgress<ProgressChangedEventArgs> progress);
    Task SaveAsync(DocumentViewModel document, string path, IProgress<ProgressChangedEventArgs> progress, SaveTarget? target = null);
    Task AutosaveAsync(DocumentViewModel document, IProgress<ProgressChangedEventArgs> progress) =>
        throw new NotSupportedException();
}

public sealed class DocumentService : IDocumentService
{
    private static string DataDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TEdit5");
    public static string AutosaveDirectory => Path.Combine(DataDirectory, "autosave");
    public static string BackupDirectory => Path.Combine(DataDirectory, "backups");

    public static string CanonicalPath(string path)
    {
        var extension = Path.GetExtension(path);
        if (extension.Length > 4 && extension.StartsWith(".bak", StringComparison.OrdinalIgnoreCase) &&
            extension.AsSpan(4).IndexOfAnyExceptInRange('0', '9') < 0)
            path = path[..^extension.Length];
        else if (extension.Length > 1 && extension.AsSpan(1).IndexOfAnyExceptInRange('0', '9') < 0 &&
                 path.AsSpan(0, path.Length - extension.Length).EndsWith(".TEdit", StringComparison.OrdinalIgnoreCase))
            path = path[..^extension.Length];
        return TEdit.Common.FilePathUtility.NormalizeWorldFilePath(path);
    }

    public static string SidecarPath(string path) => TwldFile.PairedSidecarPath(path);

    /// <summary>Whether Save can write to the document's own file without asking for another one.</summary>
    public static bool CanSaveInPlace(DocumentViewModel document) => document.OriginalBackupPath == null &&
        Path.GetExtension(document.FilePath)?.ToLowerInvariant() is { } extension &&
        (extension == ".wld" || extension == ".world" && document.World.IsWinPhone);

    public static string? ExternalChange(DocumentViewModel document, string path) =>
        WorldFileState.Read(path).ExternalChange(document.World);

    public ObservableCollection<DocumentViewModel> Documents { get; } = [];

    private readonly EditorPreferences _preferences;
    private readonly string _autosaves;
    private readonly string? _backups;

    public DocumentService(EditorPreferences? preferences = null)
        : this(preferences ?? new(), AutosaveDirectory, preferences?.Persist == true ? BackupDirectory : null) { }

    internal DocumentService(EditorPreferences preferences, string autosaves, string? backups)
    {
        _preferences = preferences;
        _autosaves = autosaves;
        _backups = backups;
    }

    public async Task<World> OpenAsync(string path, IProgress<ProgressChangedEventArgs> progress)
    {
        if (_backups != null && path == CanonicalPath(path) &&
            !WorldFiles.SameDirectory(path, _backups) && !WorldFiles.SameDirectory(path, _autosaves))
        {
            try { await Task.Run(() => WorldFiles.Snapshot(path, _backups, _preferences.MaxBackups)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // As in WPF, a read-only backup directory must not prevent opening a world.
                DesktopDiagnostics.Warn("world.snapshot.failed", ex);
            }
        }
        var source = WorldFileState.Read(path);
        var (world, error) = await World.LoadWorldAsync(path, progress: progress);
        if (world != null) source.Track(world);
        if (error != null)
        {
            if (world?.Tiles is { Length: > 0 } tiles && tiles.GetLength(0) == world.TilesWide &&
                tiles.GetLength(1) == world.TilesHigh && (!world.IsTModLoader || world.TwldData != null))
                throw new RecoverableWorldException(world, error);
            throw error;
        }
        return world ?? throw new InvalidDataException();
    }

    public async Task SaveAsync(DocumentViewModel document, string path, IProgress<ProgressChangedEventArgs> progress, SaveTarget? target = null)
    {
        string code = "world.save-as";
        try
        {
            path = Path.GetFullPath(path);
            if (target == null && document.OriginalBackupPath == null && string.Equals(document.FilePath, path,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                code = "world.save";
            if (path != CanonicalPath(path) || WorldFiles.SamePath(document.OriginalBackupPath, path))
                throw new IOException(path);
            await WorldFiles.SaveAsync(document.World, path, _preferences.MaxBackups, progress, target?.Version ?? 0,
                target?.PreserveAll ?? true, target?.WinPhone == true, document.OriginalBackupPath);
            document.MarkSaved(path);
            DesktopDiagnostics.Info(code, "status=ok");
        }
        catch (Exception error)
        {
            DesktopDiagnostics.Warn(code + ".failed", error);
            throw;
        }
    }

    public async Task AutosaveAsync(DocumentViewModel document, IProgress<ProgressChangedEventArgs> progress)
    {
        try
        {
            Directory.CreateDirectory(_autosaves);
            string name = Path.GetFileNameWithoutExtension(document.FilePath) ?? $"newworld-{document.World.WorldId}";
            string path = Path.Combine(_autosaves, name + ".autosave");
            if (WorldFiles.SamePath(document.OriginalBackupPath, path))
                path = Path.Combine(_autosaves, name + ".recovered.autosave");
            await WorldFiles.AutosaveAsync(document.World, path, progress);
            DesktopDiagnostics.Info("world.autosave", "status=ok");
        }
        catch (Exception error)
        {
            DesktopDiagnostics.Warn("world.autosave.failed", error);
            throw;
        }
    }
}
