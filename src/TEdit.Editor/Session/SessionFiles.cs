using System;
using System.ComponentModel;
using System.IO;
using System.Threading.Tasks;
using TEdit.Terraria;
using TEdit.Terraria.IO;
using TEdit.Terraria.TModLoader;

namespace TEdit.Editor.Session;

public sealed record SaveTarget(int Version, bool PreserveAll, bool WinPhone = false);

public sealed class RecoverableWorldException(World world, Exception error) : IOException(error.Message, error)
{
    public World World { get; } = world;
}

public enum SaveRefusal { None, PathRequired, FileChanged }

/// <summary>An explicit save keeps the current format unless the caller requests conversion.</summary>
public sealed class WorldSave(string path, SaveTarget? target = null)
{
    public string Path { get; } = path;
    public SaveTarget? Target { get; } = target;
    internal World? Source { get; private init; }
    internal WorldFileState? Accepted { get; private init; }
    public string? ChangedPath { get; private init; }

    // Save As has its own overwrite prompt. An explicit version takes precedence over the extension.
    public static WorldSave SaveAs(EditorSession session, string path, SaveTarget? target = null)
    {
        if (target == null && path.EndsWith(".world", StringComparison.OrdinalIgnoreCase))
            target = new(0, true, WinPhone: true);
        if (target == null && session.World.IsWinPhone)
            target = new((int)session.World.Version, true);
        return new(path, target);
    }

    public static WorldSave InPlace(EditorSession session, SaveTarget? target = null)
    {
        if (!SessionFiles.CanSaveInPlace(session)) throw new InvalidOperationException();
        var path = System.IO.Path.GetFullPath(session.FilePath!);
        // Carry the exact pair inspected before confirmation through to publication.
        var accepted = WorldFileState.Read(path);
        return new(path, target) {
            Source = session.World,
            Accepted = accepted,
            ChangedPath = accepted.ExternalChange(session.World)
        };
    }

    public static SaveRefusal TryUnattended(EditorSession session, out WorldSave? save)
    {
        save = null;
        if (session.OriginalBackupPath != null || session.FilePath is not { } path ||
            !path.EndsWith(".wld", StringComparison.OrdinalIgnoreCase) ||
            !WorldFileState.IsTracked(session.World, path)) return SaveRefusal.PathRequired;
        var request = InPlace(session);
        if (request.ChangedPath != null) return SaveRefusal.FileChanged;
        save = request;
        return SaveRefusal.None;
    }
}

public sealed partial class SessionFiles(string autosaves, string? backups, int maxBackups,
    bool snapshotOnOpen = true, Action<string, Exception?>? log = null)
{
    public (string FilePath, string? OriginalBackupPath) Identify(string path)
    {
        var canonical = CanonicalPath(path);
        bool backup = !string.Equals(path, canonical, StringComparison.OrdinalIgnoreCase) ||
            WorldFiles.SameDirectory(path, autosaves) || backups != null && WorldFiles.SameDirectory(path, backups);
        return (canonical, backup ? path : null);
    }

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
    public static bool CanSaveInPlace(EditorSession document) => document.OriginalBackupPath == null &&
        Path.GetExtension(document.FilePath)?.ToLowerInvariant() is { } extension &&
        (extension == ".wld" || extension == ".world" && document.World.IsWinPhone);

    public static string? ExternalChange(EditorSession document, string path) =>
        WorldFileState.Read(path).ExternalChange(document.World);

    public async Task<World> OpenAsync(string path, IProgress<ProgressChangedEventArgs>? progress = null)
    {
        if (snapshotOnOpen && backups != null && path == CanonicalPath(path) &&
            !WorldFiles.SameDirectory(path, backups) && !WorldFiles.SameDirectory(path, autosaves))
        {
            try { await Task.Run(() => WorldFiles.Snapshot(path, backups, maxBackups)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // As in WPF, a read-only backup directory must not prevent opening a world.
                log?.Invoke("world.snapshot.failed", ex);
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

    public Task SaveAsync(EditorSession document, string path, IProgress<ProgressChangedEventArgs>? progress = null,
        SaveTarget? target = null) => SaveAsync(document, new WorldSave(path, target), progress);

    public async Task SaveAsync(EditorSession document, WorldSave save, IProgress<ProgressChangedEventArgs>? progress = null)
    {
        var target = save.Target;
        string code = "world.save-as";
        try
        {
            using var operation = document.EnterMutation();
            var path = Path.GetFullPath(save.Path);
            if (save.Source != null && (save.Source != document.World ||
                !WorldFiles.SamePath(document.FilePath, path) || !CanSaveInPlace(document)))
                throw new IOException(path);
            if (target == null && document.OriginalBackupPath == null && string.Equals(document.FilePath, path,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                code = "world.save";
            if (path != CanonicalPath(path) || WorldFiles.SamePath(document.OriginalBackupPath, path))
                throw new IOException(path);
            await WorldFiles.SaveAsync(document.World, path, maxBackups, progress, target?.Version ?? 0,
                target?.PreserveAll ?? true, target?.WinPhone == true, document.OriginalBackupPath, save.Accepted);
            document.MarkSaved(path);
            log?.Invoke(code, null);
        }
        catch (Exception error)
        {
            log?.Invoke(code + ".failed", error);
            throw;
        }
    }

    public string AutosavePath(EditorSession document)
    {
        string name = Path.GetFileNameWithoutExtension(document.FilePath) ?? $"newworld-{document.World.WorldId}";
        string path = Path.Combine(autosaves, name + ".autosave");
        if (WorldFiles.SamePath(document.OriginalBackupPath, path))
            path = Path.Combine(autosaves, name + ".recovered.autosave");
        return path;
    }

    public async Task AutosaveAsync(EditorSession document, IProgress<ProgressChangedEventArgs>? progress = null,
        Func<Task<bool>>? persist = null)
    {
        try
        {
            using var operation = document.EnterMutation();
            Directory.CreateDirectory(autosaves);
            string path = AutosavePath(document);
            await WorldFiles.AutosaveAsync(document.World, path, progress);
            // A browser write is only durable after the host syncs its virtual filesystem.
            if (persist != null && !await persist()) return;
            document.MarkAutosaved();
            log?.Invoke("world.autosave", null);
        }
        catch (Exception error)
        {
            log?.Invoke("world.autosave.failed", error);
            throw;
        }
    }
}
