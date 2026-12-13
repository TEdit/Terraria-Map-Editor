using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using TEdit.Mcp;
using TEdit.Properties;
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit5.Views.Tools;

namespace TEdit5.Tests.Tools;

public class McpSettingsTests
{
    private static MainWindowViewModel Model() =>
        new(new DocumentService(), new ToolSelectionViewModel([]), new EditorPreferences());

    private static void Click(SettingsDialog dialog, string name)
    {
        var action = dialog.GetVisualDescendants().OfType<Button>()
            .Single(button => (button.IsDefault || button.IsCancel) && Equals(button.Content, name));
        action.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    [AvaloniaFact]
    public async Task DisabledLifecycleAndCancelledDraftNeverCreateAHost()
    {
        using var model = Model();
        Assert.Equal(new McpPreferences(), model.Preferences.McpServer);
        await model.InitializeMcpAsync();
        Assert.Null(model.McpServer);
        var owner = new Window();
        owner.Show();
        try
        {
            var pending = SettingsDialog.ShowAsync(owner, model);
            var dialog = Assert.IsType<SettingsDialog>(Assert.Single(owner.OwnedWindows));
            var section = dialog.FindControl<Expander>("McpSection")!;
            dialog.FindControl<TextBox>("SearchBox")!.Text = Language.mcp_enable;
            dialog.UpdateLayout();
            Assert.True(section.IsVisible);
            Assert.True(section.IsExpanded);
            Assert.Equal(Language.mcp_host_Disabled, dialog.FindControl<TextBlock>("McpStatus")!.Text);
            Assert.False(dialog.FindControl<TextBox>("McpCredential")!.IsVisible);
            Assert.False(dialog.FindControl<Button>("McpIssue")!.IsEffectivelyEnabled);
            var enabled = dialog.FindControl<CheckBox>("McpEnabled")!;
            var edits = dialog.FindControl<CheckBox>("McpEdit")!;
            var scripts = dialog.FindControl<CheckBox>("McpScripts")!;
            Assert.False(enabled.IsChecked);
            Assert.False(edits.IsChecked);
            Assert.False(scripts.IsEffectivelyEnabled);
            enabled.IsChecked = true;
            edits.IsChecked = true;
            Assert.True(scripts.IsEffectivelyEnabled);
            scripts.IsChecked = true;
            edits.IsChecked = false;
            Assert.False(scripts.IsChecked);
            Assert.False(scripts.IsEffectivelyEnabled);
            Assert.False(dialog.FindControl<Button>("McpIssue")!.IsEffectivelyEnabled);
            Assert.Equal(new McpPreferences(), model.Preferences.McpServer);
            Assert.Null(model.McpServer);
            Click(dialog, Language.settings_cancel);
            await pending;
            Assert.Equal(new McpPreferences(), model.Preferences.McpServer);
            Assert.Null(model.McpServer);
        }
        finally
        {
            owner.Close();
            await model.ShutdownMcpAsync();
        }
    }

    [AvaloniaTheory]
    [InlineData("1023", 1024)]
    [InlineData("65536", 65535)]
    [InlineData("bad", 24567)]
    public async Task PortValidationKeepsDraftOpenAndDisabledSavePersistsNoSecrets(string invalid, int valid)
    {
        using var model = Model();
        var owner = new Window();
        owner.Show();
        try
        {
            var pending = SettingsDialog.ShowAsync(owner, model);
            var dialog = Assert.IsType<SettingsDialog>(Assert.Single(owner.OwnedWindows));
            var port = dialog.FindControl<TextBox>("McpPort")!;
            Assert.Equal(new McpPreferences().Port.ToString(), port.Text);
            port.Text = invalid;
            Click(dialog, Language.settings_save);
            Assert.False(pending.IsCompleted);
            Assert.True(dialog.FindControl<Expander>("McpSection")!.IsExpanded);
            Assert.Equal(Language.mcp_port, dialog.FindControl<TextBlock>("McpStatus")!.Text);
            Assert.Equal(new McpPreferences(), model.Preferences.McpServer);
            port.Text = valid.ToString();
            Click(dialog, Language.settings_save);
            await pending;
            Assert.Null(model.McpServer);
            var preferences = model.Preferences.McpServer;
            Assert.Equal(new McpPreferences(Port: valid), preferences);
            var saved = JsonSerializer.Serialize(preferences);
            Assert.Equal(preferences, JsonSerializer.Deserialize<McpPreferences>(saved));
            Assert.DoesNotContain("token", saved, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("credential", saved, StringComparison.OrdinalIgnoreCase);
        }
        finally { owner.Close(); }
    }
}
