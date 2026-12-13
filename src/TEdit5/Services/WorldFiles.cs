using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using static TEdit5.Services.DocumentService;

namespace TEdit5.Services;

// Stage both outputs on the destination volume. Publishing the world is the last
// step. If it fails, the old sidecar is restored without touching the world.
internal sealed class WorldFiles : IDisposable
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
        if (SamePath(destination, SidecarPath(destination))) throw new IOException(destination);
        // A Windows Phone export or an autosave may share its basename with a
        // desktop world. Its save must never replace that world's companion.
        if (!destination.EndsWith(".wld", StringComparison.OrdinalIgnoreCase) &&
            File.Exists(Path.ChangeExtension(destination, ".wld")) && File.Exists(SidecarPath(destination)))
            throw new IOException(SidecarPath(destination));
        _stage = Directory.CreateDirectory(Path.Combine(folder, $".tedit-{Guid.NewGuid():N}")).FullName;
    }

    private static StringComparison Comparison => OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    internal static bool SamePath(string? left, string right) => left != null &&
        string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), Comparison);

    internal static bool SameDirectory(string path, string folder) =>
        SamePath(Path.GetDirectoryName(Path.GetFullPath(path)), folder);

    internal static void Snapshot(string source, string directory, int max)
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
                File.Exists(SidecarPath(file)) == File.Exists(SidecarPath(destination)))
            .OrderByDescending(file => file, StringComparer.Ordinal).Skip(max))
        {
            File.Delete(file);
            File.Delete(SidecarPath(file));
        }
    }

    public static void Copy(string source, string destination)
    {
        using var files = new WorldFiles(destination);
        File.Copy(source, files.StagedWorld);
        if (File.Exists(SidecarPath(source)))
            File.Copy(SidecarPath(source), SidecarPath(files.StagedWorld));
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
        if (File.Exists(SidecarPath(_destination)))
            File.Copy(SidecarPath(_destination), SidecarPath(backup));
        MovePair(backup, slots[0], overwrite: true);
    }

    public void Publish(bool overwrite = true) => MovePair(StagedWorld, _destination, overwrite);

    private void MovePair(string source, string destination, bool overwrite)
    {
        string sidecar = SidecarPath(destination);
        string next = SidecarPath(source);
        string previous = Path.Combine(_stage, Path.GetRandomFileName());
        if (Directory.Exists(sidecar) || (!overwrite && File.Exists(sidecar)))
            throw new IOException(sidecar);
        bool hadOld = File.Exists(sidecar);
        bool hasNew = File.Exists(next);
        if (hadOld && !File.Exists(destination) && !Directory.Exists(destination))
            throw new IOException(sidecar);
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
