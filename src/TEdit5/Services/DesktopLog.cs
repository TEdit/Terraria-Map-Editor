using System;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using TEdit.Services;

namespace TEdit5.Services;

// One log family per process, matching CrashReportSession's three-file ZIP limit.
// Close each append immediately so the Help menu and external readers see it on Windows.
internal sealed class DesktopLog
{
    private const int MaxFileBytes = 2 * 1024 * 1024;
    private static readonly Regex Code = new(@"\A[A-Za-z][A-Za-z0-9._-]{0,63}\z");
    // Accept the structured fields emitted by the desktop, never arbitrary key-value dumps.
    private const string Fact = @"(?:version|os|architecture|dotnet|renderer|backend|exit|exception|status|kind|source|" +
        @"count|sheets|rebuilt|skipped|archives|storage|folder|vanilla|local|tmod|mods|cloud|cloudCount|recent|" +
        @"recentCount|cached|total|tab|filter|visible)=[A-Za-z0-9._+-]+";
    private static readonly Regex Facts = new($@"\A{Fact}(?: {Fact})*\z");
    private static readonly Regex FileName = new(@"\ATEdit_[0-9]{8}_[0-9]{6}_[0-9a-f]{32}\.[012]\.txt\z");
    private readonly object _gate = new();
    private CrashReportSession? _session;
    private string? _lastEvent;
    private long _lastWrite;
    internal string DirectoryPath { get; }

    internal DesktopLog(string directory, string version)
    {
        DirectoryPath = directory;
        try
        {
            _session = CrashReportSession.Start(directory, version);
            if (_session != null) PruneCompletedLogs();
        }
        catch (Exception) { /* Diagnostics must not prevent startup. */ }
    }

    private void PruneCompletedLogs()
    {
        if (!WorldCache.IsPlainDirectory(DirectoryPath)) return;
        var oldest = DateTime.UtcNow.AddDays(-7);
        foreach (var file in new DirectoryInfo(DirectoryPath).EnumerateFiles("TEdit_*.txt"))
        {
            if (!FileName.IsMatch(file.Name) || !WorldCache.IsPlainFile(file) || file.LastWriteTimeUtc >= oldest) continue;
            var marker = Path.Combine(DirectoryPath, file.Name[..^6] + ".pending");
            if (!File.Exists(marker)) file.Delete();
        }
    }

    internal void Write(string level, string code, string? detail)
    {
        lock (_gate)
        {
            if (_session == null || string.IsNullOrEmpty(code) || !Code.IsMatch(code)) return;
            try
            {
                var message = $"{level} {code}";
                if (detail is { Length: > 0 and <= 240 } && Facts.IsMatch(detail)) message += " " + detail;
                if (_lastEvent == message && Stopwatch.GetElapsedTime(_lastWrite) < TimeSpan.FromSeconds(1)) return;

                var line = $"{DateTime.UtcNow:O} {message}{Environment.NewLine}";
                string Log(int part) => Path.Combine(DirectoryPath, $"{CrashReportSession.CurrentLogStem}.{part}.txt");
                var current = new FileInfo(Log(0));
                if (current.Exists && current.Length + line.Length > MaxFileBytes)
                {
                    if (File.Exists(Log(1))) File.Move(Log(1), Log(2), overwrite: true);
                    File.Move(current.FullName, Log(1));
                }
                File.AppendAllText(current.FullName, line);
                _lastEvent = message;
                _lastWrite = Stopwatch.GetTimestamp();
            }
            catch (Exception) { /* A locked, full or removed log directory must not interrupt editing. */ }
        }
    }

    internal void Finish(int exitCode)
    {
        lock (_gate)
        {
            if (_session == null) return;
            Write("INFO", "desktop.shutdown", $"exit={exitCode}");
            try
            {
                using (_session) _session.Discard();
            }
            catch (Exception) { /* A failed cleanup must not change the application's exit code. */ }
            _session = null;
        }
    }
}
