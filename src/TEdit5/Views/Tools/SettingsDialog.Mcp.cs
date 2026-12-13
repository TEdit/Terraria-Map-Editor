using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using ModelContextProtocol.Client;
using TEdit.Mcp;
using TEdit.Properties;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Tools;

namespace TEdit5.Views.Tools;

public partial class SettingsDialog
{
    private sealed record Choice<T>(T Id, string Label)
    {
        public override string ToString() => Label;
    }

    private readonly MainWindowViewModel? _ownerModel;
    private bool _applying;
    private AgentSetup? _agentSetup;
    private CancellationTokenSource? _check;
    private McpServerService? Running => _ownerModel?.McpServer is { State: HostState.Running } host ? host : null;
    private Guid? Profile => (McpClients.SelectedItem as Choice<Guid>)?.Id;
    private static string AgentExecutable => Path.Combine(AppContext.BaseDirectory,
        OperatingSystem.IsWindows() ? "TEdit5.exe" : "TEdit5");

    private void InitializeMcp()
    {
        var draft = _ownerModel?.Preferences.McpServer ?? new McpPreferences();
        McpEnabled.IsChecked = draft.Enabled;
        McpEdit.IsChecked = draft.AllowEdits;
        McpScripts.IsChecked = draft.AllowEdits && draft.AllowScripts;
        McpEdit.IsCheckedChanged += (_, _) =>
        {
            if (McpEdit.IsChecked != true) McpScripts.IsChecked = false;
        };
        McpPort.Text = draft.Port.ToString(CultureInfo.InvariantCulture);
        AgentClient.ItemsSource = Enum.GetValues<AgentProduct>()
            .Select(p => new Choice<AgentProduct>(p, AgentSetup.Name(p))).ToArray();
        AgentClient.SelectedIndex = 0;
        SizeChanged += (_, args) => McpScroll.MaxHeight = Math.Clamp(args.NewSize.Height - 205, 95, 290);
        Closing += (_, args) => { if (_applying) args.Cancel = true; };
        Closed += (_, _) =>
        {
            _check?.Cancel();
            ShowCredential("");
        };
        RefreshHost();
    }

    private void ShowMcpError(string message)
    {
        if (DataContext is SettingsViewModel settings && !settings.ShowMcp) settings.Search = "";
        McpSection.IsExpanded = true;
        McpStatus.Text = message;
        McpPort.Focus();
        McpPort.SelectAll();
        McpStatus.BringIntoView();
    }

    private async void Save(object? sender, RoutedEventArgs args)
    {
        if (_applying || DataContext is not SettingsViewModel { CanSave: true }) return;
        if (!int.TryParse(McpPort.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int port) ||
            port is < 1024 or > 65535)
        {
            ShowMcpError(Language.mcp_port);
            return;
        }

        // Only Save commits permission changes. Merely inspecting profiles uses the live service below.
        if (_ownerModel != null)
        {
            bool edits = McpEdit.IsChecked == true;
            var requested = new McpPreferences(McpEnabled.IsChecked == true, port, edits, edits && McpScripts.IsChecked == true);
            _applying = true;
            IsEnabled = false;
            bool success;
            try
            {
                _check?.Cancel();
                await _ownerModel.ApplyMcpAsync(requested);
                success = requested.Enabled ? Running != null :
                    _ownerModel.McpServer is null or { State: HostState.Disabled };
            }
            catch (Exception)
            {
                success = false;
            }
            finally
            {
                IsEnabled = true;
                _applying = false;
            }
            if (!success)
            {
                RefreshHost();
                ShowMcpError(_ownerModel.McpServer?.State is HostState.PortBusy or HostState.OtherEditor
                    ? McpStatus.Text! : Language.mcp_host_Fault);
                return;
            }
            _ownerModel.Preferences.McpServer = requested;
        }
        Close(true);
    }

    private void RefreshHost(object? sender, RoutedEventArgs args) => RefreshHost();

    private void RefreshHost()
    {
        var host = Running;
        var state = _ownerModel?.McpServer?.State ?? HostState.Disabled;
        McpStatus.Text = host?.Preferences switch
        {
            { AllowEdits: true, AllowScripts: true } => Language.mcp_scripts_enabled,
            { AllowEdits: true } => Language.mcp_drawing_enabled,
            _ => Language.ResourceManager.GetString("mcp_host_" + state, Language.Culture)
        };
        McpManagement.IsEnabled = host != null;
        McpEndpoint.Text = host?.Endpoint ?? "";
        McpSetup.Text = host == null ? "" : string.Format(Language.mcp_setup_prompt, host.Endpoint);

        var profile = Profile;
        var operation = (McpHistory.SelectedItem as Choice<Guid>)?.Id;
        var profiles = host?.Profiles.List().Select(p => new Choice<Guid>(p.Key, p.Value)).ToArray();
        McpClients.ItemsSource = profiles;
        McpClients.SelectedItem = profiles?.FirstOrDefault(p => p.Id == profile);
        var history = host?.Operations.History().Select(op => new Choice<Guid>(op.Id,
            op.Id + " · " + Language.ResourceManager.GetString("mcp_" + op.Status, Language.Culture))).ToArray();
        McpHistory.ItemsSource = history;
        McpHistory.SelectedItem = history?.FirstOrDefault(op => op.Id == operation);
        McpRevoke.IsEnabled = Profile != null;
        CancelMcpOperation.IsEnabled = McpHistory.SelectedItem != null;
        UpdateAgentSetup();
    }

    private void HistoryChanged(object? sender, SelectionChangedEventArgs args) =>
        CancelMcpOperation.IsEnabled = McpHistory.SelectedItem != null;

    private void CancelOperation(object? sender, RoutedEventArgs args)
    {
        if (McpHistory.SelectedItem is Choice<Guid> operation)
            Running?.Operations.Find(null, operation.Id, true);
        RefreshHost();
    }

    private void ClientProfileChanged(object? sender, SelectionChangedEventArgs args)
    {
        ShowCredential("");
        McpRevoke.IsEnabled = Profile != null;
        UpdateAgentSetup();
    }

    private void ShowCredential(string value)
    {
        McpCredential.Text = value;
        McpCredential.IsVisible = McpCopyToken.IsVisible = value.Length > 0;
    }

    private void IssueProfile(object? sender, RoutedEventArgs args)
    {
        if (Running is not { } host) return;
        ShowCredential("");
        try
        {
            var credential = host.Profiles.Issue(McpName.Text ?? "");
            var id = Guid.ParseExact(credential[..32], "N");
            RefreshHost();
            McpClients.SelectedItem = McpClients.Items.OfType<Choice<Guid>>().Single(p => p.Id == id);
            ShowCredential("Bearer " + credential);
        }
        catch (Exception) { McpStatus.Text = Language.mcp_profile_error; }
    }

    private async void RevokeProfile(object? sender, RoutedEventArgs args)
    {
        if (Running is not { } host || Profile is not Guid profile || _applying) return;
        ShowCredential("");
        _check?.Cancel();
        _applying = true;
        IsEnabled = false;
        try
        {
            await host.RevokeAsync(profile);
            RefreshHost();
        }
        catch (Exception) { McpStatus.Text = Language.mcp_profile_error; }
        finally
        {
            IsEnabled = true;
            _applying = false;
        }
    }

    private async Task CopyTextAsync(TextBox field)
    {
        field.Focus();
        field.SelectAll();
        try
        {
            if (Clipboard != null && field.Text is { Length: > 0 } value)
                await Clipboard.SetTextAsync(value);
        }
        catch (Exception) { /* Keep text selected for manual copying. */ }
    }

    private async void CopyToken(object? sender, RoutedEventArgs args) => await CopyTextAsync(McpCredential);
    private async void CopyMcpSetup(object? sender, RoutedEventArgs args) => await CopyTextAsync(McpSetup);
    private async void CopyAgent(object? sender, RoutedEventArgs args) => await CopyTextAsync(AgentPreview);

    private void UpdateAgentSetup(object? sender, RoutedEventArgs args) => UpdateAgentSetup();

    private void UpdateAgentSetup()
    {
        _check?.Cancel();
        _agentSetup = null;
        if (AgentClient.SelectedItem is Choice<AgentProduct> client)
        {
            AgentWorkspace.IsEnabled = AgentSetup.SupportsWorkspace(client.Id);
            if (!AgentWorkspace.IsEnabled) AgentWorkspace.IsChecked = false;
            if (Running is { } host && Profile is Guid id)
                _agentSetup = AgentSetup.Create(client.Id, AgentWorkspace.IsChecked == true, host.Endpoint, AgentExecutable, id);
        }
        AgentActions.IsEnabled = _agentSetup != null;
        AgentTarget.Text = _agentSetup?.Target ?? "";
        AgentPreview.Text = _agentSetup?.Preview ?? "";
        AgentResult.Text = Profile == null ? Language.agent_profile : "";
    }

    private async void ExportAgent(object? sender, RoutedEventArgs args)
    {
        if (_agentSetup is not { } setup) return;
        try
        {
            using var file = await StorageProvider.SaveFilePickerAsync(new()
            {
                Title = Language.toolbar_export,
                SuggestedFileName = "tedit-agent." + setup.Extension,
                DefaultExtension = setup.Extension,
                ShowOverwritePrompt = false
            });
            if (file == null) return;
            if (file.TryGetLocalPath() is not { } path) throw new IOException();
            setup.ExportNewFile(path);
        }
        catch (Exception) { AgentResult.Text = Language.agent_export_error; }
    }

    private async void CheckAgent(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button button || _agentSetup is not { } setup || Running is not { } host ||
            Profile is not Guid profile || _check != null) return;

        button.IsEnabled = false;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        _check = timeout;
        var instance = host.Instance;
        bool ok = false;
        try
        {
            await using var client = await McpClient.CreateAsync(new StdioClientTransport(new()
            {
                Command = AgentExecutable,
                Arguments = [AgentBridge.Argument, host.Endpoint, "--profile", profile.ToString("N")]
            }), cancellationToken: timeout.Token);
            var response = await client.CallToolAsync("get_status", cancellationToken: timeout.Token);
            ok = response.StructuredContent?.GetProperty("data").GetProperty("instanceId").GetGuid() == instance;
        }
        catch (Exception) { ok = false; }
        finally
        {
            if (ReferenceEquals(setup, _agentSetup) && Profile == profile && Running?.Instance == instance && IsVisible)
                AgentResult.Text = ok ? Language.agent_ok : Language.agent_failed;
            _check = null;
            button.IsEnabled = true;
        }
    }
}
