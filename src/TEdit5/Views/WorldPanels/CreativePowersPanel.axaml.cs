using Avalonia.Controls;
using Avalonia.Interactivity;
using TEdit5.ViewModels.WorldPanels;

namespace TEdit5.Views.WorldPanels;

public partial class CreativePowersPanel : UserControl
{
    public CreativePowersPanel() => InitializeComponent();

    private CreativePowersViewModel Model => (CreativePowersViewModel)DataContext!;

    private void Load(object? sender, RoutedEventArgs e) => Model.Load();
    private void Save(object? sender, RoutedEventArgs e) => Model.Save();
}
