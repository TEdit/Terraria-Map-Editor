using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using TEdit.UI.Xaml.Dialog;

namespace TEdit.Services;

/// <summary>
/// WPF-UI based dialog service implementation using MessageBox.
/// Uses MessageBox instead of ContentDialog to avoid WPF airspace issues
/// with the DirectX/XNA rendering control.
/// </summary>
public class TEditDialogService : IDialogService
{
    // The prompt list and WPF windows are owned by the editor dispatcher.
    private readonly Dictionary<Guid, (string Kind, Window Window)> _editorPrompts = new();

    internal object[] PendingEditorPrompts() => _editorPrompts
        .Where(prompt => prompt.Value.Window.IsVisible)
        .Select(prompt => (object)new { id = prompt.Key, kind = prompt.Value.Kind }).ToArray();

    internal bool DismissEditorPrompt(Guid id)
    {
        if (!_editorPrompts.TryGetValue(id, out var prompt) || !prompt.Window.IsVisible) return false;
        // WPF's close path completes the message box with its neutral result.
        prompt.Window.Close();
        return true;
    }

    internal async Task<Wpf.Ui.Controls.MessageBoxResult> ShowEditorPromptAsync(string kind, Wpf.Ui.Controls.MessageBox window)
    {
        var id = Guid.NewGuid();
        _editorPrompts.Add(id, (kind, window));
        try { return await window.ShowDialogAsync(); }
        finally { _editorPrompts.Remove(id); }
    }

    internal async Task<bool> ShowWorldLoadConfirmationAsync(string title, string message)
    {
        var window = CreateMessageBox(message, title, DialogButton.YesNo);
        return await ShowEditorPromptAsync("world_load_confirmation", window) == Wpf.Ui.Controls.MessageBoxResult.Primary;
    }

    /// <inheritdoc/>
    public async Task<DialogResponse> ShowMessageAsync(
        string message,
        string caption,
        DialogButton button = DialogButton.OK,
        DialogImage image = DialogImage.Information,
        CancellationToken cancellationToken = default)
    {
        var messageBox = CreateMessageBox(message, caption, button);
        var result = await messageBox.ShowDialogAsync(cancellationToken: cancellationToken);
        return MapMessageBoxResult(result, button);
    }

    /// <inheritdoc/>
    public async Task<DialogResponse> ShowExceptionAsync(
        string message,
        DialogImage image = DialogImage.Error,
        CancellationToken cancellationToken = default)
    {
        return await ShowMessageAsync(message, Properties.Language.common_error, DialogButton.OK, image, cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<bool> ShowConfirmationAsync(
        string title,
        string message,
        CancellationToken cancellationToken = default)
    {
        var result = await ShowMessageAsync(message, title, DialogButton.YesNo, DialogImage.Question, cancellationToken);
        return result == DialogResponse.Yes;
    }

    /// <inheritdoc/>
    public async Task ShowAlertAsync(
        string title,
        string message,
        CancellationToken cancellationToken = default)
    {
        await ShowMessageAsync(message, title, DialogButton.OK, DialogImage.Information, cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<DialogResponse> ShowWarningAsync(
        string title,
        string message,
        DialogButton button = DialogButton.OK,
        CancellationToken cancellationToken = default)
    {
        return await ShowMessageAsync(message, title, button, DialogImage.Warning, cancellationToken);
    }

    #region Private Helpers

    private static Wpf.Ui.Controls.MessageBox CreateMessageBox(string message, string caption, DialogButton button)
    {
        var window = new Wpf.Ui.Controls.MessageBox
        {
            Title = caption,
            Content = message,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = Application.Current.MainWindow
        };
        ConfigureButtons(window, button);
        return window;
    }

    private static void ConfigureButtons(Wpf.Ui.Controls.MessageBox messageBox, DialogButton button)
    {
        switch (button)
        {
            case DialogButton.OK:
                messageBox.PrimaryButtonText = Properties.Language.common_ok;
                messageBox.IsPrimaryButtonEnabled = true;
                messageBox.IsSecondaryButtonEnabled = false;
                break;
            case DialogButton.OKCancel:
                messageBox.PrimaryButtonText = Properties.Language.common_ok;
                messageBox.CloseButtonText = Properties.Language.common_cancel;
                messageBox.IsPrimaryButtonEnabled = true;
                messageBox.IsSecondaryButtonEnabled = false;
                break;
            case DialogButton.YesNo:
                messageBox.PrimaryButtonText = Properties.Language.common_yes;
                messageBox.SecondaryButtonText = Properties.Language.common_no;
                messageBox.IsPrimaryButtonEnabled = true;
                messageBox.IsSecondaryButtonEnabled = true;
                break;
            case DialogButton.YesNoCancel:
                messageBox.PrimaryButtonText = Properties.Language.common_yes;
                messageBox.SecondaryButtonText = Properties.Language.common_no;
                messageBox.CloseButtonText = Properties.Language.common_cancel;
                messageBox.IsPrimaryButtonEnabled = true;
                messageBox.IsSecondaryButtonEnabled = true;
                break;
        }
    }

    private static DialogResponse MapMessageBoxResult(Wpf.Ui.Controls.MessageBoxResult result, DialogButton button)
    {
        return result switch
        {
            Wpf.Ui.Controls.MessageBoxResult.Primary => button == DialogButton.YesNo || button == DialogButton.YesNoCancel
                ? DialogResponse.Yes
                : DialogResponse.OK,
            Wpf.Ui.Controls.MessageBoxResult.Secondary => DialogResponse.No,
            Wpf.Ui.Controls.MessageBoxResult.None => button == DialogButton.OK
                ? DialogResponse.OK
                : DialogResponse.Cancel,
            _ => DialogResponse.None
        };
    }

    #endregion
}
