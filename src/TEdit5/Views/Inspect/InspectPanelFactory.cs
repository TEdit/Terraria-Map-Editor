using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using TEdit.Editor;
using TEdit.Properties;
using TEdit.ViewModel;
using TEdit5.ViewModels;

namespace TEdit5.Views.Inspect;

public static class InspectPanelFactory
{
    public static Control Create(SidebarTab id, DocumentViewModel document) => id switch
    {
        SidebarTab.Find => QueryPanels.Find(document),
        SidebarTab.Filter => QueryPanels.Filter(document),
        SidebarTab.Analysis => Analysis(document),
        SidebarTab.Sprites => new SpriteBrowser { DataContext = document.Inspection.GetSprites(document) },
        SidebarTab.TileEntities => new ObjectEditor(document, entitiesOnly: true),
        SidebarTab.SpecialTiles => new ObjectEditor(document, entitiesOnly: false),
        SidebarTab.NbtExplorer => new NbtExplorer { Document = document },
        _ => throw new ArgumentOutOfRangeException(nameof(id))
    };

    internal static Button Button(string label, Action? click = null)
    {
        var button = new Button { Content = label, HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center };
        if (click != null) button.Click += (_, _) => click();
        return button;
    }

    internal static Grid Row(string columns, params Control[] cells)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(columns), ColumnSpacing = 6 };
        for (int i = 0; i < cells.Length; i++)
        {
            Grid.SetColumn(cells[i], i);
            grid.Children.Add(cells[i]);
        }
        return grid;
    }

    internal static TextBlock Label(string text) => new()
    {
        Text = text, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap
    };

    internal static TextBlock RowLabel(string text)
    {
        var label = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis };
        ToolTip.SetTip(label, text);
        return label;
    }

    internal static DockPanel Panel(string heading, Control content, Control? top = null, Control? bottom = null)
    {
        var panel = new DockPanel { Margin = new Thickness(6) };
        var title = Label(heading);
        title.Classes.Add("heading");
        title.Margin = new Thickness(0, 0, 0, 5);
        DockPanel.SetDock(title, Dock.Top);
        panel.Children.Add(title);
        if (top != null)
        {
            DockPanel.SetDock(top, Dock.Top);
            top.Margin = new Thickness(0, 0, 0, 6);
            panel.Children.Add(top);
        }
        if (bottom != null)
        {
            DockPanel.SetDock(bottom, Dock.Bottom);
            bottom.Margin = new Thickness(0, 6, 0, 0);
            panel.Children.Add(bottom);
        }
        panel.Children.Add(content);
        return panel;
    }

    private static Control Analysis(DocumentViewModel document)
    {
        var run = Button(Language.tool_analyze_analyze_button);
        var save = Button(Language.tool_analyze_save_button);
        var status = Label("");
        var output = new TextBox
        {
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Stretch, IsReadOnly = true
        };
        ScrollViewer.SetVerticalScrollBarVisibility(output, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
        save.IsEnabled = false;
        run.Click += async (_, _) =>
        {
            using var operation = document.TryBeginOperation(Language.tool_analyze_title);
            if (operation == null) return;
            status.Text = "";
            try
            {
                output.Text = await Task.Run(() => WorldAnalysis.AnalyzeWorld(document.World));
                save.IsEnabled = true;
            }
            catch (Exception error) { status.Text = error.Message; }
        };
        save.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(save) is not { } owner) return;
            try
            {
                var report = output.Text;
                using var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = Language.dialog_save_world_analysis,
                    DefaultExtension = "txt", FileTypeChoices = [FilePickerFileTypes.TextPlain]
                });
                if (file == null) return;
                await using var stream = await file.OpenWriteAsync();
                if (stream.CanSeek) stream.SetLength(0);
                await using var writer = new StreamWriter(stream);
                await writer.WriteAsync(report);
                status.Text = file.Name;
            }
            catch (Exception error) { status.Text = error.Message; }
        };
        return Panel(Language.tool_analyze_title, output, Row("*,*", run, save), status);
    }
}
