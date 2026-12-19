using TEdit.Editor.Session;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit.UI.Xaml;
using TEdit5.Services;

namespace TEdit5.Views;

public sealed class SaveAsVersionDialog : Window
{
    public SaveAsVersionDialog()
    {
        Title = Language.saveas_title;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Width = 520;
        Height = 470;
        MinWidth = 300;
        MinHeight = 200;
        var header = new TextBlock { Text = Language.saveas_instruction, Classes = { "heading" } };
        var preserve = new CheckBox { Content = Language.saveas_preserve_all };
        var cancel = new Button { Content = Language.common_cancel, IsCancel = true, Padding = new Thickness(12, 4),
            Background = Avalonia.Media.Brush.Parse("#E64136") };
        cancel.Click += (_, _) => Close(null);
        DockPanel.SetDock(cancel, Dock.Right);
        var footer = new DockPanel { Margin = new Thickness(0, 10, 0, 0), Children = { cancel, preserve } };
        var versions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
        var config = WorldConfiguration.SaveConfiguration;
        foreach (var version in config.GameVersionToSaveVersion.Keys.OrderByDescending(v => v, DottedVersionComparer.Instance))
        {
            var button = new Button { Content = version, Width = 70, Margin = new Thickness(4),
                HorizontalContentAlignment = HorizontalAlignment.Center };
            button.Click += (_, _) => Close(new SaveTarget(config.GetDataForGameVersion(version).SaveVersion, preserve.IsChecked == true));
            versions.Children.Add(button);
        }
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        Content = new DockPanel { Margin = new Thickness(10), Children = { header, footer, new ScrollViewer { Content = versions } } };
    }
}
