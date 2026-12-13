using System.Text.Json;
using Avalonia.Controls;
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

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task DisabledLifecycleAndCancelledDraftNeverCreateAHost()
    {
        using var model = Model();
        await Assert.That(model.Preferences.McpServer).IsEqualTo(new McpPreferences());
        await model.InitializeMcpAsync();
        await Assert.That(model.McpServer).IsNull();
        var owner = new Window();
        owner.Show();
        try
        {
            var pending = SettingsDialog.ShowAsync(owner, model);
            var dialog = owner.OwnedWindows.ShouldHaveSingleItem().ShouldBeOfType<SettingsDialog>();
            var section = dialog.FindControl<Expander>("McpSection")!;
            dialog.FindControl<TextBox>("SearchBox")!.Text = Language.mcp_enable;
            dialog.UpdateLayout();
            await Assert.That(section.IsVisible).IsTrue();
            await Assert.That(section.IsExpanded).IsTrue();
            await Assert.That(dialog.FindControl<TextBlock>("McpStatus")!.Text).IsEqualTo(Language.mcp_host_Disabled);
            await Assert.That(dialog.FindControl<TextBox>("McpCredential")!.IsVisible).IsFalse();
            await Assert.That(dialog.FindControl<Button>("McpIssue")!.IsEffectivelyEnabled).IsFalse();
            var enabled = dialog.FindControl<CheckBox>("McpEnabled")!;
            var edits = dialog.FindControl<CheckBox>("McpEdit")!;
            var scripts = dialog.FindControl<CheckBox>("McpScripts")!;
            await Assert.That(enabled.IsChecked).IsFalse();
            await Assert.That(edits.IsChecked).IsFalse();
            await Assert.That(scripts.IsEffectivelyEnabled).IsFalse();
            enabled.IsChecked = true;
            edits.IsChecked = true;
            await Assert.That(scripts.IsEffectivelyEnabled).IsTrue();
            scripts.IsChecked = true;
            edits.IsChecked = false;
            await Assert.That(scripts.IsChecked).IsFalse();
            await Assert.That(scripts.IsEffectivelyEnabled).IsFalse();
            await Assert.That(dialog.FindControl<Button>("McpIssue")!.IsEffectivelyEnabled).IsFalse();
            await Assert.That(model.Preferences.McpServer).IsEqualTo(new McpPreferences());
            await Assert.That(model.McpServer).IsNull();
            Click(dialog, Language.settings_cancel);
            await pending;
            await Assert.That(model.Preferences.McpServer).IsEqualTo(new McpPreferences());
            await Assert.That(model.McpServer).IsNull();
        }
        finally
        {
            owner.Close();
            await model.ShutdownMcpAsync();
        }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments("1023", 1024)]
    [Arguments("65536", 65535)]
    [Arguments("bad", 24567)]
    public async Task PortValidationKeepsDraftOpenAndDisabledSavePersistsNoSecrets(string invalid, int valid)
    {
        using var model = Model();
        var owner = new Window();
        owner.Show();
        try
        {
            var pending = SettingsDialog.ShowAsync(owner, model);
            var dialog = owner.OwnedWindows.ShouldHaveSingleItem().ShouldBeOfType<SettingsDialog>();
            var port = dialog.FindControl<TextBox>("McpPort")!;
            await Assert.That(port.Text).IsEqualTo(new McpPreferences().Port.ToString());
            port.Text = invalid;
            Click(dialog, Language.settings_save);
            await Assert.That(pending.IsCompleted).IsFalse();
            await Assert.That(dialog.FindControl<Expander>("McpSection")!.IsExpanded).IsTrue();
            await Assert.That(dialog.FindControl<TextBlock>("McpStatus")!.Text).IsEqualTo(Language.mcp_port);
            await Assert.That(model.Preferences.McpServer).IsEqualTo(new McpPreferences());
            port.Text = valid.ToString();
            Click(dialog, Language.settings_save);
            await pending;
            await Assert.That(model.McpServer).IsNull();
            var preferences = model.Preferences.McpServer;
            await Assert.That(preferences).IsEqualTo(new McpPreferences(Port: valid));
            var saved = JsonSerializer.Serialize(preferences);
            await Assert.That(JsonSerializer.Deserialize<McpPreferences>(saved)).IsEqualTo(preferences);
            await Assert.That(saved.Contains("token", StringComparison.OrdinalIgnoreCase)).IsFalse();
            await Assert.That(saved.Contains("credential", StringComparison.OrdinalIgnoreCase)).IsFalse();
        }
        finally { owner.Close(); }
    }
}
