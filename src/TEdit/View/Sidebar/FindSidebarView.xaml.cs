using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using TEdit.ViewModel;

namespace TEdit.View.Sidebar;

public partial class FindSidebarView : UserControl
{
    private readonly FindSidebarViewModel _vm;

    public FindSidebarView()
    {
        InitializeComponent();
        _vm = ViewModelLocator.GetFindSidebarViewModel();
        DataContext = _vm;
        PreviewMouseWheel += ScrollCompactList;
        SizeChanged += (_, e) =>
        {
            if (e.NewSize.Width < 340 && e.NewSize.Height < 360)
                Categories.Template = (ControlTemplate)Resources["CompactFindTabs"];
            else
                Categories.ClearValue(Control.TemplateProperty);
        };
    }

    private static void ScrollCompactList(object sender, MouseWheelEventArgs e)
    {
        // The picker scrolls in pixels, the results in items. A system wheel
        // step can skip several choices when only one or two rows fit.
        ListBoxItem? row = null;
        for (var source = e.OriginalSource as Visual; source != null; source = VisualTreeHelper.GetParent(source) as Visual)
        {
            if (source is ListBoxItem item) row = item;
            if (source is not ScrollViewer viewer || row == null) continue;
            if (viewer.ActualHeight >= 4 * row.ActualHeight || viewer.ScrollableHeight == 0) return;
            var list = ItemsControl.ItemsControlFromItemContainer(row);
            if (list == null) return;
            var step = VirtualizingPanel.GetScrollUnit(list) == ScrollUnit.Item ? 1 : LayoutInformation.GetLayoutSlot(row).Height;
            viewer.ScrollToVerticalOffset(viewer.VerticalOffset - System.Math.Sign(e.Delta) * step);
            e.Handled = true;
            return;
        }
    }
}
