using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using TEdit.Terraria.TModLoader;

namespace TEdit.Terraria.IO;

/// <summary>
/// Replaces a world and its .twld sidecar together. Both outputs are staged on the destination volume, and
/// publishing the world is the last step. If it fails, the old sidecar is restored without touching the world.
/// </summary>
public sealed class WorldFiles : IDisposable
{
    private readonly string _destination;
    private readonly string _stage;
    private bool _retain;
    public string StagedWorld => Path.Combine(_stage, "new.wld");

    public WorldFiles(string destination)
    {
        _destination = destination;
        string folder = Path.GetDirectoryName(Path.GetFullPath(destination))!;
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException(folder);
        if (SamePath(destination, TwldFile.PairedSidecarPath(destination))) throw new IOException(destination);
        // A Windows Phone export or an autosave may share its basename with a
        // desktop world. Its save must never replace that world's companion.
        if (!destination.EndsWith(".wld", StringComparison.OrdinalIgnoreCase) &&
            File.Exists(Path.ChangeExtension(destination, ".wld")) && File.Exists(TwldFile.PairedSidecarPath(destination)))
            throw new IOException($"{TwldFile.PairedSidecarPath(destination)} belongs to another world with the same name.");
        _stage = Directory.CreateDirectory(Path.Combine(folder, $".tedit-{Guid.NewGuid():N}")).FullName;
    }

    /// <summary>
    /// Saves the open world to <paramref name="path"/> and keeps the previous files as .TEdit backups. When this
    /// throws, the world file, its sidecar and the state of the open world are as they were before.
    /// </summary>
    /// <param name="version">The desktop version to write, or 0 to keep the world's own format.</param>
    /// <param name="protectedBackup">The backup that the world was opened from. It is never rotated away.</param>
    /// <param name="accepted">The state of the files that may be replaced. By default, their state now.</param>
    /// <param name="keepSidecar">Keep an existing sidecar when the world has no mod data of its own.</param>
    public static Task SaveAsync(World world, string path, int maxBackups, IProgress<ProgressChangedEventArgs>? progress = null,
        int version = 0, bool preserveAll = true, bool winPhone = false, string? protectedBackup = null,
        WorldFileState? accepted = null, bool keepSidecar = false)
    {
        // Writing a large world takes a while, so check again before anything is replaced.
        accepted ??= WorldFileState.Read(path);
        return WriteAsync(world, path, progress, version, preserveAll, winPhone, autosave: false, files =>
        {
            string sidecar = TwldFile.PairedSidecarPath(path), staged = TwldFile.PairedSidecarPath(files.StagedWorld);
            if (keepSidecar && File.Exists(sidecar) && !File.Exists(staged)) File.Copy(sidecar, staged);
            accepted.ThrowIfChanged();
            files.Backup(maxBackups, protectedBackup);
            accepted.ThrowIfChanged();
            files.Publish();
        });
    }

    /// <summary>Saves a copy in the world's own format. The open world still belongs to its own file.</summary>
    public static Task AutosaveAsync(World world, string path, IProgress<ProgressChangedEventArgs>? progress = null) =>
        WriteAsync(world, path, progress, 0, true, false, autosave: true, files => files.Publish());

    private static async Task WriteAsync(World world, string path, IProgress<ProgressChangedEventArgs>? progress,
        int version, bool preserveAll, bool winPhone, bool autosave, Action<WorldFiles> publish)
    {
        var lastSave = world.LastSave;
        var revision = world.FileRevision;
        uint worldVersion = world.Version;
        bool phone = world.IsWinPhone;
        bool success = false;
        using var files = new WorldFiles(path);
        try
        {
            if (winPhone)
            {
                await World.SaveWinPhoneAsync(world, path, progress, bytes =>
                {
                    File.WriteAllBytes(files.StagedWorld, bytes);
                    publish(files);
                });
            }
            else
            {
                if (version == 0 && !phone && (world.IsV0 || worldVersion == 38)) version = (int)worldVersion;
                await World.SaveAsync(world, files.StagedWorld, versionOverride: version,
                    incrementRevision: !autosave, preserveAll: preserveAll, progress: progress);
                await Task.Run(() => publish(files));
            }
            success = true;
            if (!autosave) WorldFileState.Read(path).Track(world);
        }
        finally
        {
            if (!success || autosave)
            {
                world.LastSave = lastSave;
                world.Version = worldVersion;
                world.IsWinPhone = phone;
                if (world.FileRevision != revision) world.FileRevision = revision;
            }
        }
    }

    private static StringComparison Comparison => OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public static bool SamePath(string? left, string right) => left != null &&
        string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), Comparison);

    public static bool SameDirectory(string path, string folder) =>
        SamePath(Path.GetDirectoryName(Path.GetFullPath(path)), folder);

    public static void Snapshot(string source, string directory, int max)
    {
        Directory.CreateDirectory(directory);
        var prefix = Path.GetFileNameWithoutExtension(source) + ".";
        const string format = "yyyyMMddHHmmssfffffff";
        string stamp = DateTime.UtcNow.ToString(format, CultureInfo.InvariantCulture);
        var destination = Path.Combine(directory, prefix + stamp + ".wld");
        Copy(source, destination);
        foreach (var file in Directory.EnumerateFiles(directory, "*.wld")
            .Where(file => Path.GetFileNameWithoutExtension(file).StartsWith(prefix, Comparison) &&
                DateTime.TryParseExact(Path.GetFileNameWithoutExtension(file)[prefix.Length..], format,
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out _) &&
                File.Exists(TwldFile.PairedSidecarPath(file)) == File.Exists(TwldFile.PairedSidecarPath(destination)))
            .OrderByDescending(file => file, StringComparer.Ordinal).Skip(max))
        {
            File.Delete(file);
            File.Delete(TwldFile.PairedSidecarPath(file));
        }
    }

    public static void Copy(string source, string destination)
    {
        using var files = new WorldFiles(destination);
        File.Copy(source, files.StagedWorld);
        if (File.Exists(TwldFile.PairedSidecarPath(source)))
            File.Copy(TwldFile.PairedSidecarPath(source), TwldFile.PairedSidecarPath(files.StagedWorld));
        files.Publish(overwrite: false);
    }

    public void Backup(int max, string? protectedSource)
    {
        if (!File.Exists(_destination)) return;
        string Slot(int index) => index == 1 ? _destination + ".TEdit" : _destination + ".TEdit." + index;
        // Do not move the generation currently being recovered.
        var slots = Enumerable.Range(1, max).Select(Slot).Where(file => !SamePath(protectedSource, file)).ToArray();
        if (slots.Length == 0) slots = [Slot(2)];
        for (int i = slots.Length - 1; i > 0; --i)
        {
            if (File.Exists(slots[i - 1])) MovePair(slots[i - 1], slots[i], overwrite: true);
        }
        string backup = Path.Combine(_stage, "backup.wld");
        File.Copy(_destination, backup);
        if (File.Exists(TwldFile.PairedSidecarPath(_destination)))
            File.Copy(TwldFile.PairedSidecarPath(_destination), TwldFile.PairedSidecarPath(backup));
        MovePair(backup, slots[0], overwrite: true);
    }

    public void Publish(bool overwrite = true) => MovePair(StagedWorld, _destination, overwrite);

    private void MovePair(string source, string destination, bool overwrite)
    {
        string sidecar = TwldFile.PairedSidecarPath(destination);
        string next = TwldFile.PairedSidecarPath(source);
        string previous = Path.Combine(_stage, Path.GetRandomFileName());
        if (Directory.Exists(sidecar) || (!overwrite && File.Exists(sidecar)))
            throw new IOException(sidecar);
        bool hadOld = File.Exists(sidecar);
        bool hasNew = File.Exists(next);
        if (hadOld && !File.Exists(destination) && !Directory.Exists(destination))
            throw new IOException($"{sidecar} has no world file beside it. Move it or save to another name.");
        if (hadOld) File.Move(sidecar, previous);
        bool replaced = false;
        try
        {
            if (hasNew)
            {
                File.Move(next, sidecar);
                replaced = true;
            }
            File.Move(source, destination, overwrite);
        }
        catch
        {
            try
            {
                if (replaced) File.Move(sidecar, next);
                if (hadOld) File.Move(previous, sidecar);
            }
            catch
            {
                // Keep the files recoverable even if the filesystem rejects rollback.
                _retain = true;
                throw;
            }
            throw;
        }
    }

    public void Dispose()
    {
        if (_retain) return;
        try { Directory.Delete(_stage, recursive: true); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning(error.ToString());
        }
    }
}
