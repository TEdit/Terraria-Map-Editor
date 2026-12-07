using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Shouldly;
using TEdit.Configuration;
using TEdit.Tests.Scripting;
using TEdit.UI.Xaml;
using TEdit.View.Sidebar;
using TEdit.ViewModel;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;
using Wpf.Ui.Markup;
using Xunit;
using WpfButton = System.Windows.Controls.Button;
using WpfTabItem = System.Windows.Controls.TabItem;
using WpfToggleButton = System.Windows.Controls.Primitives.ToggleButton;

namespace TEdit.Tests.Configuration;

[Collection("Production editor")]
public class SidebarPanelTests
{
    [Fact]
    public async Task SidebarPanelViewsShareVisibilityAndCanOpenHiddenShortcuts()
    {
        await ProductionExecutionTests.Ui.Value.InvokeAsync(() =>
        {
            var dictionaries = Application.Current.Resources.MergedDictionaries;
            ResourceDictionary[] added =
            [
                new ThemesDictionary { Theme = ApplicationTheme.Dark },
                new ControlsDictionary(),
                new() { Source = new Uri("/TEdit;component/Themes/GlobalStyles.xaml", UriKind.Relative) },
                new() { Source = new Uri("/TEdit;component/Themes/Icons.xaml", UriKind.Relative) }
            ];
            foreach (var dictionary in added)
                dictionaries.Add(dictionary);

            var settings = UserSettingsService.Current;
            var original = settings.HiddenSidebarPanels;
            var originalOrder = settings.SidebarPanelOrder;
            try
            {
                settings.HiddenSidebarPanels = [];
                SidebarPanel.ResetOrder();
                var tabControl = new SidebarTabControl
                {
                    DataContext = new TestWorldState(),
                    Style = (Style)Application.Current.FindResource("ActivityBarTabControl")
                };
                tabControl.BeginInit();
                foreach (var panel in SidebarPanel.ByIndex)
                {
                    tabControl.Items.Add(new WpfTabItem
                    {
                        Content = panel.Name,
                        Style = (Style)Application.Current.FindResource("ActivityBarItem")
                    });
                }
                tabControl.EndInit();
                tabControl.SelectedIndex = (int)SidebarTab.WorldProperties;
                tabControl.IsPanelPickerOpen = true;
                var settingsView = new PanelVisibilityView();
                var surface = new StackPanel { Children = { tabControl, settingsView } };
                surface.Measure(new Size(450, 2000));
                surface.Arrange(new Rect(0, 0, 450, 2000));
                surface.UpdateLayout();

                var find = SidebarPanel.ByIndex[(int)SidebarTab.Find];
                var findTab = (WpfTabItem)tabControl.Items[(int)SidebarTab.Find];
                var sidebarView = Descendants<PanelVisibilityView>(tabControl).Single();
                var historyTab = (WpfTabItem)tabControl.Items[(int)SidebarTab.History];
                var creative = SidebarPanel.ByIndex[(int)SidebarTab.Creative];
                var player = SidebarPanel.ByIndex[(int)SidebarTab.PlayerEditor];
                player.Position.ShouldBe(creative.Position + 1);
                player.Color.ShouldBe(creative.Color);
                RailOffset(findTab).ShouldBeGreaterThan(RailOffset(historyTab));

                var moveFindUp = Descendants<WpfButton>(settingsView)
                    .Single(button => ReferenceEquals(button.DataContext, find) && Equals(button.ToolTip, SidebarPanel.MoveUpTitle));
                moveFindUp.RaiseEvent(new RoutedEventArgs(WpfButton.ClickEvent));
                surface.UpdateLayout();

                RailOffset(findTab).ShouldBeLessThan(RailOffset(historyTab));
                settings.SidebarPanelOrder.ShouldContain(SidebarTab.Find);
                tabControl.SelectedIndex.ShouldBe((int)SidebarTab.WorldProperties);
                var sidebarSwitch = FindSwitch(sidebarView, find);
                var settingsSwitch = FindSwitch(settingsView, find);
                sidebarSwitch.IsChecked.ShouldBe(true);
                settingsSwitch.IsChecked.ShouldBe(true);

                foreach (var id in new[] { SidebarTab.WorldProperties, SidebarTab.Sprites, SidebarTab.Clipboard })
                {
                    var required = SidebarPanel.ByIndex[(int)id];
                    FindSwitch(sidebarView, required).Visibility.ShouldBe(Visibility.Collapsed);
                    FindSwitch(settingsView, required).Visibility.ShouldBe(Visibility.Collapsed);
                }

                var sidebarFindIcon = Descendants<SymbolIcon>(sidebarView)
                    .Single(icon => ReferenceEquals(icon.DataContext, find) && icon.Name == "SymbolIcon");
                sidebarFindIcon.Foreground.ShouldBe(find.Color);
                var specialTiles = SidebarPanel.ByIndex[(int)SidebarTab.SpecialTiles];
                var chestIcon = Descendants<System.Windows.Shapes.Path>(sidebarView)
                    .Single(path => ReferenceEquals(path.DataContext, specialTiles) && path.Name == "GeometryIcon");
                chestIcon.Data.ShouldNotBeNull();
                chestIcon.Fill.ShouldBe(specialTiles.Color);

                sidebarSwitch.SetCurrentValue(WpfToggleButton.IsCheckedProperty, false);
                settingsSwitch.IsChecked.ShouldBe(false);
                settings.HiddenSidebarPanels.ShouldContain(SidebarTab.Find);
                findTab.Visibility.ShouldBe(Visibility.Collapsed);
                tabControl.IsPanelPickerOpen.ShouldBeTrue();

                SidebarTabControl.OpenPanelCommand.CanExecute(find, tabControl).ShouldBeTrue();
                SidebarTabControl.OpenPanelCommand.Execute(find, tabControl);
                tabControl.SelectedIndex.ShouldBe((int)SidebarTab.Find);
                tabControl.SelectedContent.ShouldBe(find.Name);
                tabControl.IsPanelPickerOpen.ShouldBeFalse();

                settingsSwitch.SetCurrentValue(WpfToggleButton.IsCheckedProperty, true);
                sidebarSwitch.IsChecked.ShouldBe(true);
                findTab.Visibility.ShouldBe(Visibility.Visible);

                tabControl.IsPanelPickerOpen = true;
                sidebarSwitch.SetCurrentValue(WpfToggleButton.IsCheckedProperty, false);
                tabControl.IsPanelPickerOpen.ShouldBeTrue();
                tabControl.SelectedContent.ShouldBe(find.Name);

                var reset = Descendants<WpfButton>(sidebarView).Single(button => Equals(button.Content, SidebarPanel.ResetOrderTitle));
                reset.RaiseEvent(new RoutedEventArgs(WpfButton.ClickEvent));
                settings.SidebarPanelOrder.ShouldBeEmpty();
                find.ShowOnRail.ShouldBeFalse();
                find.Position.ShouldBeGreaterThan(SidebarPanel.ByIndex[(int)SidebarTab.History].Position);

                var history = SidebarPanel.ByIndex[(int)SidebarTab.History];
                history.MoveRelativeTo(creative, after: true);
                history.Position.ShouldBe(creative.Position + 1);
                tabControl.SelectedIndex.ShouldBe((int)SidebarTab.Find);
                var movement = new Vector(0, SystemParameters.MinimumVerticalDragDistance + 1);
                SidebarTabControl.IsReorderGesture(SidebarTabControl.ReorderHold - TimeSpan.FromMilliseconds(1), movement).ShouldBeFalse();
                SidebarTabControl.IsReorderGesture(SidebarTabControl.ReorderHold, new Vector()).ShouldBeFalse();
                SidebarTabControl.IsReorderGesture(SidebarTabControl.ReorderHold, movement).ShouldBeTrue();
            }
            finally
            {
                settings.HiddenSidebarPanels = original;
                settings.SidebarPanelOrder = originalOrder;
                foreach (var dictionary in added)
                    dictionaries.Remove(dictionary);
            }
        }).Task.WaitAsync(TimeSpan.FromSeconds(15));
    }

    private static ToggleSwitch FindSwitch(DependencyObject root, SidebarPanel panel) =>
        Descendants<ToggleSwitch>(root).Single(toggle => ReferenceEquals(toggle.DataContext, panel));

    private static double RailOffset(FrameworkElement item) =>
        System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot(item).Top;

    private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T match)
                yield return match;
            foreach (var descendant in Descendants<T>(child))
                yield return descendant;
        }
    }

    public sealed class TestWorldState
    {
        public bool IsWorldInteractionEnabled => true;
    }
}
