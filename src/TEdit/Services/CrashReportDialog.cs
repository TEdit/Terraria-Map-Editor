using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using TEdit.Configuration;
using TEdit.Properties;
using Prompt = Wpf.Ui.Controls.MessageBox;
using PromptResult = Wpf.Ui.Controls.MessageBoxResult;

namespace TEdit.Services;

internal static class CrashReportDialog
{
    private const string ForumUrl = "https://discord.com/channels/325008069232689152/1036454857684566016";

    public static async Task OfferPreviousAsync(Window owner)
    {
        if (!owner.IsLoaded || !UserSettingsService.Current.ShowCrashReportPrompt) return;

        try
        {
            using var previous = CrashReportSession.FindPrevious(ErrorLogging.LogDirectory);
            if (previous == null) return;

            var neverShow = new CheckBox
            {
                Content = Language.diagnostics_never_show_again,
                Margin = new Thickness(0, 12, 0, 0)
            };
            var prompt = new Prompt
            {
                Owner = owner,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Title = Language.menu_help_save_diagnostics,
                Content = new StackPanel
                {
                    MaxWidth = 420,
                    Children =
                    {
                        new TextBlock { Text = Language.diagnostics_previous_prompt, TextWrapping = TextWrapping.Wrap },
                        neverShow
                    }
                },
                PrimaryButtonText = Language.common_save,
                SecondaryButtonText = Language.diagnostics_skip_report,
                CloseButtonText = Language.diagnostics_remind_later,
                IsPrimaryButtonEnabled = true,
                IsSecondaryButtonEnabled = true
            };

            var answer = await prompt.ShowDialogAsync();
            if (neverShow.IsChecked == true)
                UserSettingsService.Current.ShowCrashReportPrompt = false;

            if (answer == PromptResult.Secondary || (answer == PromptResult.Primary && Save(owner, previous.Save)))
                previous.Discard();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ErrorLogging.LogWarn($"Could not check for an unexpected exit: {ex.Message}");
        }
    }

    public static void SaveCurrent(Window owner) => Save(owner,
        destination => CrashReportSession.SaveCurrent(destination, ErrorLogging.LogDirectory, ErrorLogging.Version));

    private static bool Save(Window owner, Action<string> save)
    {
        var dialog = new SaveFileDialog
        {
            Title = Language.menu_help_save_diagnostics,
            Filter = Language.diagnostics_zip_filter,
            DefaultExt = ".zip",
            FileName = $"TEdit-diagnostics-{DateTime.Now:yyyyMMdd-HHmmss}.zip"
        };
        if (dialog.ShowDialog(owner) != true) return false;

        try
        {
            save(dialog.FileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(owner, string.Format(Language.diagnostics_save_failed, ex.Message), Language.common_error,
                MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }

        if (MessageBox.Show(owner, string.Format(Language.diagnostics_share_prompt, dialog.FileName),
                Language.menu_help_save_diagnostics, MessageBoxButton.YesNo, MessageBoxImage.Information,
                MessageBoxResult.No) == MessageBoxResult.Yes)
        {
            try
            {
                Process.Start(new ProcessStartInfo(ForumUrl) { UseShellExecute = true })?.Dispose();
            }
            catch (Win32Exception)
            {
                MessageBox.Show(owner, string.Format(Language.diagnostics_forum_failed, ForumUrl), Language.common_error,
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        return true;
    }
}
