using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using TEdit.Properties;
using TEdit.Services;

namespace TEdit5.Services;

internal static class DesktopDiagnostics
{
    private static string Version => typeof(App).Assembly.GetName().Version!.ToString();
    private static readonly string Logs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "TEdit5", "logs");
    internal static string CurrentLog => Path.Combine(Logs, CrashReportSession.CurrentLogStem + ".0.txt");

    internal static CrashReportSession? Start(DiagnosticReporting? reporting = null)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is not Exception error) return;
            reporting?.ReportUnhandled(error);
            Record(error);
        };
        var session = CrashReportSession.Start(Logs, Version);
        if (session == null) return null;
        Write("startup", RuntimeInformation.FrameworkDescription);
        return session;
    }

    // The diagnostic bundle contains only structured event codes and types.
    // Never record exception messages, paths, configuration, scripts or credentials.
    internal static void Record(Exception? error)
    {
        if (error != null) Write("exception", error.GetType().FullName);
    }

    private static void Write(string code, string? detail)
    {
        try
        {
            if (Directory.Exists(Logs))
                File.AppendAllText(CurrentLog, $"{DateTime.UtcNow:O} {code} {detail}{Environment.NewLine}");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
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
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Record(error); }
    }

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
                else CrashReportSession.SaveCurrent(destination, Logs, Version);
            });
            return true;
        }
        catch (Exception error)
        {
            Record(error);
            await DialogService.MessageAsync(owner, Language.common_error, string.Format(Language.diagnostics_save_failed, error.Message));
            return false;
        }
    }
}
