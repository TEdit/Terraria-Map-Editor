using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using TEdit.Properties;

namespace TEdit5.Services;

public static class DialogService
{
    // Dismissal can only cancel a load or leave consent undecided.
    private static readonly Dictionary<Guid, (string Kind, Window Dialog)> Prompts = [];

    internal static object[] PendingEditorPrompts() => Prompts.Where(p => p.Value.Dialog.IsVisible)
        .Select(p => (object)new { id = p.Key, kind = p.Value.Kind }).ToArray();

    internal static bool DismissEditorPrompt(Guid id)
    {
        if (!Prompts.TryGetValue(id, out var prompt) || !prompt.Dialog.IsVisible) return false;
        prompt.Dialog.Close();
        return true;
    }

    internal static Task<bool?> ShowConsentAsync(Window owner, bool configured = false) =>
        ShowPromptAsync<bool?>(owner, new Views.DiagnosticConsentDialog(configured), "error_reporting");

    private static async Task<T> ShowPromptAsync<T>(Window owner, Window dialog, string kind)
    {
        var id = Guid.NewGuid();
        Prompts.Add(id, (kind, dialog));
        try { return await dialog.ShowDialog<T>(owner); }
        finally { Prompts.Remove(id); }
    }

    internal static async Task<bool> ConfirmLoadAsync(Control owner, string title, string message) =>
        await ShowCoreAsync(owner, title, message, true, Language.common_yes, Language.common_no) == 0;

    public static async Task<bool> ConfirmAsync(Control owner, string title, string message) =>
        await ShowAsync(owner, title, message, Language.common_yes, Language.common_no) == 0;

    public static Task<int> MessageAsync(Control owner, string title, string message) =>
        ShowAsync(owner, title, message, Language.common_ok);

    public static Task<int> ShowAsync(Control owner, string title, string message, params string[] choices) =>
        ShowCoreAsync(owner, title, message, false, choices);

    private static Task<int> ShowCoreAsync(Control owner, string title, string message, bool loadPrompt, params string[] choices)
    {
        var dialog = new Window
        {
            Title = title, Width = 440, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, CanResize = false
        };
        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        for (int i = 0; i < choices.Length; i++)
        {
            int result = i;
            var button = new Button { Content = choices[i], MinWidth = 72, Margin = new Thickness(4), HorizontalContentAlignment = HorizontalAlignment.Center };
            button.Click += (_, _) => dialog.Close(result);
            actions.Children.Add(button);
        }
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(18), Spacing = 18,
            Children =
            {
                new ScrollViewer { MaxHeight = 360, Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap } },
                actions
            }
        };
        return ShowOwnedAsync();

        async Task<int> ShowOwnedAsync()
        {
            if (TopLevel.GetTopLevel(owner) is not Window window) return -1;
            if (!loadPrompt) return await dialog.ShowDialog<int?>(window) ?? -1;
            return await ShowPromptAsync<int?>(window, dialog, "world_load_confirmation") ?? -1;
        }
    }
}
