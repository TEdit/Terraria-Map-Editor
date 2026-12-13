using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using TEdit5.ViewModels.WorldPanels;

namespace TEdit5.Views.WorldPanels;

public partial class NpcPanel : UserControl
{
    public NpcPanel() => InitializeComponent();

    private NpcPanelViewModel Model => (NpcPanelViewModel)DataContext!;

    private void SelectNpc(object? sender, SelectionChangedEventArgs e)
    {
        if (sender == e.Source && sender is ListBox { SelectedItem: NpcRow { WorldNpc: { } npc } })
            Model.Select(npc.Name);
    }

    private void FocusNpc(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is Grid { DataContext: NpcRow row } && Model.CanFocus)
        {
            Model.Focus(row);
            e.Handled = true;
        }
    }

    private void Add(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: NpcRow row }) Model.Add(row);
    }

    private void Remove(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: NpcRow row }) Model.Remove(row);
    }

    private void GoTo(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: NpcRow row }) Model.Focus(row);
    }
}
