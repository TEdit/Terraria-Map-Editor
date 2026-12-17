using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using TEdit.ViewModel;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Tools;
using TEdit5.Views;

namespace TEdit.Mcp
{
    public sealed record McpPreferences(bool Enabled = false, int Port = 8765, bool AllowEdits = false, bool AllowScripts = false);
}

namespace TEdit5.Services
{
    internal sealed record PortableRelease(string Version, Uri Download);

    internal static class DesktopStartup
    {
        internal const string Repository = "https://github.com/TEdit/Terraria-Map-Editor";
        internal enum Distribution { Installed, Zip, Flatpak, Unsupported }
        internal static Distribution CurrentDistribution => Distribution.Unsupported;
        internal static Window? ShowSplash(EditorPreferences preferences) => null;
        internal static Task StartAsync(MainWindow owner, MainWindowViewModel model) => Task.CompletedTask;
        internal static Task CheckForUpdatesAsync(MainWindow owner, MainWindowViewModel model) => Task.CompletedTask;
        internal static UpdateChannel DefaultUpdateChannel() => UpdateChannel.Stable;
    }
}

namespace TEdit5.ViewModels
{
    public partial class MainWindowViewModel
    {
        internal object? McpServer => null;
        internal Task InitializeMcpAsync() => Task.CompletedTask;
        internal Task ShutdownMcpAsync() => Task.CompletedTask;
    }
}

namespace TEdit5.Views.Tools
{
    public partial class SettingsDialog
    {
        private readonly MainWindowViewModel? _ownerModel;

        private void InitializeMcp()
        {
            foreach (Control section in new[] { McpSection, Paths })
                (section.Parent as Panel)?.Children.Remove(section);
            // The window launch mode shares a group with the World Explorer option, which stays.
            foreach (var group in ((Panel)GeneralOptions.Parent!).Children.OfType<StackPanel>())
                if (group.Children.OfType<ToolOptions>().Any())
                    group.Children.RemoveAll(group.Children.Where(child => child is not CheckBox).ToArray());
        }

        private void Save(object? sender, RoutedEventArgs args)
        {
            if (DataContext is SettingsViewModel { CanSave: true })
                Close(true);
        }

        private void IssueProfile(object? sender, RoutedEventArgs args) { }
        private void CopyToken(object? sender, RoutedEventArgs args) { }
        private void ClientProfileChanged(object? sender, SelectionChangedEventArgs args) { }
        private void RevokeProfile(object? sender, RoutedEventArgs args) { }
        private void CopyMcpSetup(object? sender, RoutedEventArgs args) { }
        private void UpdateAgentSetup(object? sender, SelectionChangedEventArgs args) { }
        private void UpdateAgentSetup(object? sender, RoutedEventArgs args) { }
        private void CopyAgent(object? sender, RoutedEventArgs args) { }
        private void ExportAgent(object? sender, RoutedEventArgs args) { }
        private void CheckAgent(object? sender, RoutedEventArgs args) { }
        private void HistoryChanged(object? sender, SelectionChangedEventArgs args) { }
        private void RefreshHost(object? sender, RoutedEventArgs args) { }
        private void CancelOperation(object? sender, RoutedEventArgs args) { }
    }
}
