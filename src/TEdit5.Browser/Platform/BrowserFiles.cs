using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using TEdit5.Services;
using TEdit5.ViewModels.Inspect;

namespace TEdit5.Platform;

/// <summary>
/// WebAssembly has an in-memory filesystem, so path-based code works unchanged but nothing survives a reload.
/// This class restores the user's home directory from IndexedDB at startup and writes changes back.
/// </summary>
internal static class BrowserFiles
{
    private readonly record struct Stamp(long Length, long Ticks);
    private sealed class Pending(string path) { public string Path => path; public Stamp? Seen; }

    private static readonly Dictionary<string, Stamp> Stored = new(StringComparer.Ordinal);
    private static readonly List<Pending> Downloads = [];
    private static readonly string Temporary = Path.Combine(Path.GetTempPath(), "tedit-files");
    private static bool _syncing;
    private static Task _last = Task.CompletedTask;
    /// <summary>Raised once per failure episode, for example when the storage quota is full.</summary>
    public static event Action<Exception>? StorageFailed;
    private static bool _failed;

    public static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    public static string WorldFolder => Directory.CreateDirectory(WorldExplorerViewModel.DefaultWorldFolder()).FullName;

    /// <summary>.NET reports a missing user folder as an empty path. Call this before any code reads one.</summary>
    public static void CreateUserFolders()
    {
        Directory.CreateDirectory(Home);
        foreach (var folder in new[] { Environment.SpecialFolder.ApplicationData,
                     Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.MyDocuments })
            Environment.GetFolderPath(folder, Environment.SpecialFolderOption.Create);
    }

    public static string SafeName(string name)
    {
        // These names also leave the page as downloads, so apply the Windows rules everywhere.
        name = string.Concat(name.Select(c => c < 32 || "<>:\"/\\|?*".Contains(c) ? '-' : c)).Trim().TrimEnd('.');
        return name.Length == 0 ? "TEdit" : name;
    }

    public static async Task RestoreAsync()
    {
        foreach (var path in await Page.ListFilesAsync())
        {
            if (Path.GetFullPath(path) != path || !path.StartsWith(Home.TrimEnd('/') + "/", StringComparison.Ordinal)) continue;
            double modified = await Page.LoadFileAsync(path);
            if (modified < 0) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using (var file = File.Create(path))
            {
                file.Write(Page.TakeFile(path));
                file.Flush();
                // Use the open handle. Setting a time by path aborts the whole WebAssembly runtime.
                File.SetLastWriteTimeUtc(file.SafeFileHandle, DateTimeOffset.FromUnixTimeMilliseconds((long)modified).UtcDateTime);
            }
            if (Read(path) is { } stamp) Stored[path] = stamp;
        }
    }

    private static Stamp? Read(string path)
    {
        var file = new FileInfo(path);
        return file.Exists ? new Stamp(file.Length, file.LastWriteTimeUtc.Ticks) : null;
    }

    // Staged files are renamed or deleted within one save. Logs describe a single session.
    private static bool IsPersistent(string path) =>
        !path.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) && !path.Contains("/logs/", StringComparison.Ordinal) &&
        !path.StartsWith(Path.GetTempPath(), StringComparison.Ordinal);

    /// <summary>Writes every changed file. Calls during a running pass wait for a new one.</summary>
    public static async Task<bool> SyncAsync()
    {
        while (_syncing) await _last;
        _syncing = true;
        var pass = RunAsync();
        _last = pass;
        return await pass;

        static async Task<bool> RunAsync()
        {
            try
            {
                var found = new HashSet<string>(StringComparer.Ordinal);
                foreach (var path in Directory.EnumerateFiles(Home, "*", SearchOption.AllDirectories).ToArray())
                {
                    if (!IsPersistent(path) || Read(path) is not { } stamp) continue;
                    found.Add(path);
                    if (Stored.TryGetValue(path, out var old) && old == stamp) continue;
                    var bytes = File.ReadAllBytes(path);
                    await Page.StoreFileAsync(path, bytes,
                        new DateTimeOffset(new DateTime(stamp.Ticks, DateTimeKind.Utc)).ToUnixTimeMilliseconds());
                    Stored[path] = stamp;
                }
                foreach (var path in Stored.Keys.Where(path => !found.Contains(path) && !File.Exists(path)).ToArray())
                {
                    await Page.DeleteFileAsync(path);
                    Stored.Remove(path);
                }
                _failed = false;
                return true;
            }
            catch (Exception error)
            {
                DesktopDiagnostics.Warn("browser.storage.failed", error);
                if (!_failed) StorageFailed?.Invoke(error);
                _failed = true;
                return false;
            }
            finally { _syncing = false; }
        }
    }

    /// <summary>Stores picked files. Never replaces a different world that is already in the library.</summary>
    public static IReadOnlyList<string> Import(IReadOnlyList<(string Name, byte[] Bytes)> files)
    {
        static bool IsSidecar(string name) => name.EndsWith(".twld", StringComparison.OrdinalIgnoreCase);
        static bool IsWorld(string name) => name.EndsWith(".wld", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(".world", StringComparison.OrdinalIgnoreCase);
        // A page cannot read the .wld beside a chosen .twld, and a name alone does not say which stored world
        // the mod data belongs to. Refuse before anything is stored, so a failed import changes nothing.
        if (files.FirstOrDefault(f => IsSidecar(f.Name) && !files.Any(w => IsWorld(w.Name) &&
                Path.GetFileNameWithoutExtension(w.Name).Equals(Path.GetFileNameWithoutExtension(f.Name),
                    StringComparison.OrdinalIgnoreCase))) is { Name: { } alone })
            throw new IOException(string.Format(TEdit.Properties.Language.browser_twld_needs_world, alone));
        var result = new List<string>();
        var used = new HashSet<string>();
        foreach (var (name, bytes) in files.Where(f => IsWorld(f.Name)))
        {
            string stem = Path.GetFileNameWithoutExtension(name), extension = Path.GetExtension(name);
            var sidecar = files.FirstOrDefault(f => IsSidecar(f.Name) &&
                Path.GetFileNameWithoutExtension(f.Name).Equals(stem, StringComparison.OrdinalIgnoreCase));
            // Match the desktop layout, where the World Explorer lists modded worlds separately.
            string folder = sidecar.Bytes == null ? WorldFolder : Directory.CreateDirectory(Path.Combine(
                Path.GetDirectoryName(WorldFolder)!, "tModLoader", "Worlds")).FullName;
            string path = Path.Combine(folder, stem + extension), paired = DocumentService.SidecarPath(path);
            for (int n = 2; !Matches(path, bytes) || !Matches(paired, sidecar.Bytes); n++)
            {
                path = Path.Combine(folder, $"{stem} ({n}){extension}");
                paired = DocumentService.SidecarPath(path);
            }
            if (!File.Exists(path)) File.WriteAllBytes(path, bytes);
            if (sidecar.Bytes != null)
            {
                if (!File.Exists(paired)) File.WriteAllBytes(paired, sidecar.Bytes);
                used.Add(sidecar.Name);
            }
            result.Add(path);
        }
        foreach (var (name, bytes) in files.Where(f => !IsWorld(f.Name) && !used.Contains(f.Name)))
        {
            string path = Path.Combine(Directory.CreateDirectory(Path.Combine(Temporary, Guid.NewGuid().ToString("N"))).FullName, name);
            File.WriteAllBytes(path, bytes);
            result.Add(path);
        }
        return result;

        // Usable when the name is free or holds the same bytes. A missing sidecar must stay missing.
        static bool Matches(string path, byte[]? bytes) =>
            !File.Exists(path) || (bytes != null && new FileInfo(path).Length == bytes.Length &&
                File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes));
    }

    /// <summary>Reserves a path for a file that shared code will write, then downloads it once it is complete.</summary>
    public static string Outgoing(string name)
    {
        string path = Path.Combine(Directory.CreateDirectory(Path.Combine(Temporary, Guid.NewGuid().ToString("N"))).FullName, name);
        Downloads.Add(new Pending(path));
        return path;
    }

    /// <summary>Exporters report no completion, so a file counts as complete when two ticks see the same stamp.</summary>
    public static void PollDownloads(bool idle)
    {
        foreach (var item in Downloads.ToArray())
        {
            var now = Read(item.Path);
            bool settled = idle && now is { Length: > 0 } && now == item.Seen;
            item.Seen = now;
            if (!settled) continue;
            Downloads.Remove(item);
            Download(item.Path);
            Directory.Delete(Path.GetDirectoryName(item.Path)!, recursive: true);
        }
    }

    public static void Download(string path) => Page.Download(Path.GetFileName(path), File.ReadAllBytes(path));
}
