using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using TEdit.Properties;
using TEdit5.Services;

namespace TEdit5.Views;

public partial class MainWindow
{
    internal Task OfferLanguageRestartAsync(string label)
    {
        // Test and embedded hosts own their process lifetime.
        if (Assembly.GetEntryAssembly() != typeof(App).Assembly ||
            Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop ||
            desktop.MainWindow != this || Environment.ProcessPath is not { } executable)
            return Task.CompletedTask;

        var command = LanguageRestartCommand(executable, typeof(App).Assembly.Location, desktop.Args);
        return ConfirmLanguageRestartAsync(label, () =>
        {
            // Relaunch only after Closed has persisted the last settings and placement.
            desktop.Exit += (_, _) =>
            {
                try { Process.Start(command)?.Dispose(); }
                catch (Exception error) { Trace.TraceError(error.ToString()); }
            };
        });
    }

    internal static ProcessStartInfo LanguageRestartCommand(string executable, string assemblyPath, string[]? arguments)
    {
        var command = new ProcessStartInfo(executable) { UseShellExecute = false };
        if (string.Equals(Path.GetFileNameWithoutExtension(executable), "dotnet", StringComparison.OrdinalIgnoreCase))
            command.ArgumentList.Add(assemblyPath);
        // Preserve the selected window system, but do not replay startup commands or reopen an old world.
        if (arguments?.Contains("--wayland") == true) command.ArgumentList.Add("--wayland");
        return command;
    }

    internal async Task ConfirmLanguageRestartAsync(string label, Action schedule)
    {
        if (_closing || !IsVisible || !Model.IsIdle || Model.SelectedDocument?.Paste != null) return;
        if (await DialogService.ConfirmAsync(this, Language.dialog_language_restart_title,
                string.Format(Language.dialog_language_restart_prompt, label)) && IsVisible)
            await RestartForUpdateAsync(schedule);
    }
}
