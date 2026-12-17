using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Tools;

namespace TEdit5.Views.Tools;

public partial class SettingsDialog
{
    private readonly MainWindowViewModel? _ownerModel;

    // Pages can neither accept connections nor open folders on disk, and the player editor needs AES.
    // Remove the sections: search results bind their visibility.
    private void InitializeMcp()
    {
        foreach (Control section in new[] { McpSection, Paths, Experimental })
            (section.Parent as Panel)?.Children.Remove(section);
        // The window launch mode shares a group with the World Explorer option, which stays.
        foreach (var group in ((Panel)GeneralOptions.Parent!).Children.OfType<StackPanel>())
            if (group.Children.OfType<ToolOptions>().Any())
                group.Children.RemoveAll(group.Children.Where(child => child is not CheckBox).ToArray());
    }

    private void Save(object? sender, RoutedEventArgs args)
    {
        if (DataContext is SettingsViewModel { CanSave: true }) Close(true);
    }

    // The shared markup names these handlers inside the hidden MCP section.
    private void IssueProfile(object? sender, RoutedEventArgs args) { }
    private void CopyToken(object? sender, RoutedEventArgs args) { }
    private void RevokeProfile(object? sender, RoutedEventArgs args) { }
    private void CopyMcpSetup(object? sender, RoutedEventArgs args) { }
    private void CopyAgent(object? sender, RoutedEventArgs args) { }
    private void ExportAgent(object? sender, RoutedEventArgs args) { }
    private void CheckAgent(object? sender, RoutedEventArgs args) { }
    private void RefreshHost(object? sender, RoutedEventArgs args) { }
    private void CancelOperation(object? sender, RoutedEventArgs args) { }
    private void UpdateAgentSetup(object? sender, RoutedEventArgs args) { }
    private void ClientProfileChanged(object? sender, SelectionChangedEventArgs args) { }
    private void HistoryChanged(object? sender, SelectionChangedEventArgs args) { }
}
