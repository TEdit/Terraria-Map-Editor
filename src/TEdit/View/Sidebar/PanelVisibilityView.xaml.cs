using System.Windows;
using System.Windows.Controls;
using TEdit.ViewModel;

namespace TEdit.View.Sidebar;

public partial class PanelVisibilityView : UserControl
{
    public static readonly DependencyProperty AllowOpenProperty =
        DependencyProperty.Register(nameof(AllowOpen), typeof(bool), typeof(PanelVisibilityView), new PropertyMetadata(false));

    public bool AllowOpen
    {
        get => (bool)GetValue(AllowOpenProperty);
        set => SetValue(AllowOpenProperty, value);
    }

    public PanelVisibilityView()
    {
        InitializeComponent();
    }

    private void MoveUp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: SidebarPanel panel })
            panel.Move(-1);
    }

    private void MoveDown_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: SidebarPanel panel })
            panel.Move(1);
    }

    private void ResetOrder_Click(object sender, RoutedEventArgs e) => SidebarPanel.ResetOrder();
}
