using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace TEdit.Services;

internal sealed class CrashReportSession(string markerPath, FileStream lease) : IDisposable
{
    private const string MarkerExtension = ".pending";
    private const int MaxLogFiles = 3;
    private const int MaxLogBytes = 2 * 1024 * 1024;

    private static readonly DateTimeOffset SessionStarted = DateTimeOffset.UtcNow;
    public static string CurrentLogStem { get; } = $"TEdit_{SessionStarted.LocalDateTime:yyyyMMdd_HHmmss}_{Guid.NewGuid():N}";

    public static CrashReportSession? Start(string logDirectory, string version)
    {
        var markerPath = Path.Combine(logDirectory, CurrentLogStem + MarkerExtension);
        FileStream? lease = null;
        try
        {
            Directory.CreateDirectory(logDirectory);
            lease = new FileStream(markerPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
            var metadata = Encoding.UTF8.GetBytes(SessionMetadata(version));
            lease.Write(metadata);
            lease.Flush(flushToDisk: true);
            return new CrashReportSession(markerPath, lease);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            lease?.Dispose();
            return null;
        }
    }

    public static CrashReportSession? FindPrevious(string logDirectory)
    {
        if (!Directory.Exists(logDirectory)) return null;

        foreach (var marker in Directory.GetFiles(logDirectory, "TEdit_*" + MarkerExtension)
                     .OrderByDescending(File.GetLastWriteTimeUtc))
        {
            try
            {
                // A live editor or another crash report dialog holds this file open exclusively.
                var previous = new FileStream(marker, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                if (previous.Length > 0) return new CrashReportSession(marker, previous);
                previous.Dispose();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        return null;
    }

    public void Discard()
    {
        try
        {
            // Clear the marker while it is locked so another launch cannot offer it during deletion.
            lease.SetLength(0);
            lease.Flush(flushToDisk: true);
            lease.Dispose();
            File.Delete(markerPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public void Dispose() => lease.Dispose();

    public void Save(string destination)
    {
        lease.Position = 0;
        using var reader = new StreamReader(lease, leaveOpen: true);
        SaveBundle(destination, Path.GetDirectoryName(markerPath)!, Path.GetFileNameWithoutExtension(markerPath),
            reader.ReadToEnd() + "Previous session ended unexpectedly.\n");
    }

    public static void SaveCurrent(string destination, string logDirectory, string version) =>
        SaveBundle(destination, logDirectory, CurrentLogStem, SessionMetadata(version));

    private static string SessionMetadata(string version) =>
        $"TEdit {version}\nOS: {RuntimeInformation.OSDescription} ({RuntimeInformation.ProcessArchitecture})\n" +
        $"Session started (UTC): {SessionStarted:O}\n";

    private static void SaveBundle(string destination, string logDirectory, string logStem, string metadata)
    {
        var logs = Directory.Exists(logDirectory)
            ? Directory.GetFiles(logDirectory, logStem + ".*.txt")
                .OrderByDescending(Path.GetFileName, StringComparer.Ordinal)
                .Take(MaxLogFiles).Reverse().ToArray()
            : [];
        var temporaryPath = Path.Combine(Path.GetDirectoryName(destination)!, $".tedit-report-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var archive = ZipFile.Open(temporaryPath, ZipArchiveMode.Create))
            {
                using (var writer = new StreamWriter(archive.CreateEntry("report.txt").Open()))
                {
                    writer.Write(metadata);
                    writer.WriteLine(logs.Length == 0
                        ? "No session logs were available."
                        : "Includes up to three session log files and the last 2 MiB of each file.");
                }

                foreach (var log in logs)
                {
                    using var source = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    var length = source.Length;
                    if (length > MaxLogBytes) source.Seek(length - MaxLogBytes, SeekOrigin.Begin);
                    using var target = archive.CreateEntry(Path.GetFileName(log)).Open();
                    // Copy a snapshot so a live writer cannot extend the export indefinitely.
                    var remaining = (int)Math.Min(length, MaxLogBytes);
                    var buffer = new byte[16 * 1024];
                    while (remaining > 0)
                    {
                        var read = source.Read(buffer, 0, Math.Min(remaining, buffer.Length));
                        if (read == 0) break;
                        target.Write(buffer, 0, read);
                        remaining -= read;
                    }
                }
            }

            File.Move(temporaryPath, destination, overwrite: true);
        }
        catch
        {
            try { File.Delete(temporaryPath); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }
}
