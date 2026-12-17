using TEdit.Terraria.IO;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using TEdit.Common;
using TEdit.Properties;

namespace TEdit5.Services;

/// <summary>Only direct children of the two desktop recovery folders can be cleared.</summary>
internal sealed class WorldCache(string backups, string autosaves)
{
    private static readonly string[] Timestamps = ["yyyyMMddHHmmss", "yyyyMMddHHmmssfffffff"];
    private readonly string _backups = Path.GetFullPath(backups);
    private readonly string _autosaves = Path.GetFullPath(autosaves);

    internal sealed record Snapshot(string Path, long Length, DateTime Modified, DateTime Created)
    {
        public static Snapshot Read(FileInfo file) =>
            new(file.FullName, file.Length, file.LastWriteTimeUtc, file.CreationTimeUtc);
    }

    internal sealed record Entry(string Name, Snapshot World, Snapshot? Sidecar)
    {
        public int Count => Sidecar == null ? 1 : 2;
        public long Bytes => World.Length + (Sidecar?.Length ?? 0);
    }

    internal readonly record struct Result(int Deleted, long Bytes, int Failed)
    {
        public string Message => string.Format(Language.dialog_cache_cleared_result, Deleted,
            FilePathUtility.FormatFileSize(Bytes)) + (Failed == 0 ? "" :
            Environment.NewLine + Environment.NewLine + string.Format(Language.dialog_cache_cleared_failed, Failed));
    }

    // DirectoryInfo.Exists alone follows junctions. Check each ancestor before enumerating,
    // and again immediately before deleting to reject redirects made while confirming.
    internal static bool IsPlainDirectory(string directory)
    {
        for (var current = new DirectoryInfo(directory); current != null; current = current.Parent)
            if (!current.Exists || current.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
        return true;
    }

    internal static bool IsPlainFile(FileInfo file) => file.Exists &&
        (file.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) == 0;

    public Entry[] Scan(CancellationToken token)
    {
        var entries = new List<Entry>();
        foreach (string folder in new[] { _backups, _autosaves })
        {
            token.ThrowIfCancellationRequested();
            if (!IsPlainDirectory(folder)) continue;
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles())
            {
                token.ThrowIfCancellationRequested();
                if (ReadEntry(file) is { } entry) entries.Add(entry);
            }
        }
        return entries.ToArray();
    }

    private Entry? ReadEntry(FileInfo file)
    {
        if (!IsPlainFile(file)) return null;
        string name = Path.GetFileNameWithoutExtension(file.Name);
        if (WorldFiles.SameDirectory(file.FullName, _backups) && file.Extension == ".wld")
        {
            int dot = name.LastIndexOf('.');
            if (dot <= 0 || !DateTime.TryParseExact(name[(dot + 1)..], Timestamps,
                CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) return null;
            name = name[..dot];
        }
        else if (!WorldFiles.SameDirectory(file.FullName, _autosaves) || file.Extension != ".autosave")
            return null;
        if (string.IsNullOrWhiteSpace(name) || name is "." or "..") return null;

        var sidecar = new FileInfo(DocumentService.SidecarPath(file.FullName));
        if (sidecar.LinkTarget != null || Directory.Exists(sidecar.FullName)) return null;
        if (sidecar.Exists)
        {
            if (!IsPlainFile(sidecar)) return null;
            // A user world in the autosave folder can share the very same sidecar path.
            if (file.Extension == ".autosave" && (File.Exists(Path.ChangeExtension(file.FullName, ".wld")) ||
                File.Exists(Path.ChangeExtension(file.FullName, ".world")))) return null;
        }
        return new(name, Snapshot.Read(file), sidecar.Exists ? Snapshot.Read(sidecar) : null);
    }

    public static string Prompt(Entry[] entries) => string.Format(
        Language.ResourceManager.GetString("dialog_clear_desktop_cache_prompt", Language.Culture)!,
        entries.Sum(e => e.Count), FilePathUtility.FormatFileSize(entries.Sum(e => e.Bytes)));

    public Result DeleteConfirmed(IEnumerable<Entry> entries, CancellationToken token)
    {
        int deleted = 0, failed = 0;
        long bytes = 0;
        foreach (var entry in entries)
        {
            token.ThrowIfCancellationRequested();
            int remaining = entry.Count;
            try
            {
                var file = new FileInfo(entry.World.Path);
                if (!IsPlainDirectory(file.DirectoryName!) || ReadEntry(file) != entry)
                    throw new IOException(entry.World.Path);

                DeleteFile(entry.World);
                if (entry.Sidecar != null) DeleteFile(entry.Sidecar);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Trace.TraceWarning(e.ToString());
                failed += remaining;
            }

            void DeleteFile(Snapshot expected)
            {
                var current = new FileInfo(expected.Path);
                if (!IsPlainDirectory(current.DirectoryName!) || !IsPlainFile(current) || Snapshot.Read(current) != expected)
                    throw new IOException(expected.Path);
                File.Delete(expected.Path);
                remaining--;
                deleted++;
                bytes += expected.Length;
            }
        }
        return new(deleted, bytes, failed);
    }
}
