using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using TEdit.Properties;
using TEdit.Services;
using TEdit5.ViewModels;

namespace TEdit5.Services;

internal static class DesktopDiagnostics
{
    private static string Version => MainWindowViewModel.DisplayVersion;
    private static readonly AsyncLocal<DesktopLog?> TestLog = new();
    private static volatile DesktopLog? _desktop;
    private static volatile DiagnosticReporting? _reporting;
    private static DesktopLog? Active => TestLog.Value ?? _desktop;
    private static string Logs => Active?.DirectoryPath ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TEdit5", "logs");
    internal static string CurrentLog => Path.Combine(Logs, CrashReportSession.CurrentLogStem + ".0.txt");

    // Only Program.Main owns the process session. Embedded hosts and test applications
    // can construct a shell without registering a crash handler or touching local logs.
    internal static void Start()
    {
        AppDomain.CurrentDomain.UnhandledException += Unhandled;
        _desktop = new DesktopLog(Logs, Version);
        Startup();
    }

    internal static void SetReporting(DiagnosticReporting? reporting) => _reporting = reporting;

    private static void Unhandled(object sender, UnhandledExceptionEventArgs args)
    {
        if (args.ExceptionObject is not Exception error) return;
        Warn("desktop.unhandled", error);
        _reporting?.ReportUnhandled(error);
    }

    private static void Startup()
    {
        Info("desktop.start", $"version={Version}");
        string os = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsLinux() ? "linux" :
            OperatingSystem.IsMacOS() ? "macos" : "other";
        Info("desktop.runtime", $"os={os} architecture={RuntimeInformation.ProcessArchitecture} dotnet={Environment.Version}");
    }

    // Called only when the host returns, including handled startup failures.
    // An unhandled crash must leave the pending marker for the next launch.
    internal static void Stop(int exitCode)
    {
        AppDomain.CurrentDomain.UnhandledException -= Unhandled;
        _reporting = null;
        _desktop?.Finish(exitCode);
        _desktop = null;
    }

    internal static IDisposable StartForTests(string directory, int exitCode = 0)
    {
        var previous = TestLog.Value;
        var log = new DesktopLog(directory, Version);
        TestLog.Value = log;
        Startup();
        return new TestScope(log, previous, exitCode);
    }

    private sealed class TestScope(DesktopLog log, DesktopLog? previous, int exitCode) : IDisposable
    {
        public void Dispose()
        {
            if (TestLog.Value != log) return;
            log.Finish(exitCode);
            TestLog.Value = previous;
        }
    }

    // Only code-controlled facts belong here. No paths, user text, raw traces or configuration.
    internal static void Info(string code, string? detail = null) => Active?.Write("INFO", code, detail);
    internal static void Warn(string code, Exception? error = null) =>
        Active?.Write("WARN", code, error == null ? null : $"exception={error.GetType().Name}");

    internal static void Record(Exception? error)
    {
        if (error != null) Warn("desktop.exception", error);
    }

    internal static async Task OfferPreviousAsync(Window owner, EditorPreferences preferences)
    {
        if (!preferences.ShowCrashReportPrompt) return;
        try
        {
            using var previous = CrashReportSession.FindPrevious(Logs);
            if (previous == null) return;
            int choice = await DialogService.ShowAsync(owner, Language.menu_help_save_diagnostics,
                Language.diagnostics_previous_prompt, Language.common_save, Language.diagnostics_skip_report,
                Language.diagnostics_remind_later, Language.diagnostics_never_show_again);
            if (choice == 3)
            {
                preferences.ShowCrashReportPrompt = false;
                preferences.Save();
            }
            if (choice is 1 or 3 || choice == 0 && await SaveAsync(owner, previous)) previous.Discard();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Warn("diagnostics.previous.failed", error); }
    }

    internal static void SaveCurrent(string destination) => CrashReportSession.SaveCurrent(destination, Logs, Version);

    internal static async Task<bool> SaveAsync(Window owner, CrashReportSession? previous = null)
    {
        try
        {
            var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = Language.menu_help_save_diagnostics, DefaultExtension = "zip", ShowOverwritePrompt = true,
                SuggestedFileName = $"TEdit-diagnostics-{DateTime.Now:yyyyMMdd-HHmmss}.zip",
                FileTypeChoices = [new FilePickerFileType(Language.diagnostics_zip_filter.Split('|')[0]) { Patterns = ["*.zip"] }]
            });
            if (file?.TryGetLocalPath() is not { } destination) return false;
            await Task.Run(() =>
            {
                if (previous != null) previous.Save(destination);
                else SaveCurrent(destination);
            });
            return true;
        }
        catch (Exception error)
        {
            Warn("diagnostics.save.failed", error);
            await DialogService.MessageAsync(owner, Language.common_error, string.Format(Language.diagnostics_save_failed, error.Message));
            return false;
        }
    }
}
