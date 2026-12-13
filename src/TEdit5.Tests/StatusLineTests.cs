using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.VisualTree;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit.UI;
using TEdit5.Editor;
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit5.Views;

namespace TEdit5.Tests;

public class StatusLineTests
{
    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments(800, 500, 1.25, "en")]
    [Arguments(800, 500, 1.25, "de-DE")]
    [Arguments(1280, 800, 1, "fr-FR")]
    public async Task CompassAndDepthFitWithoutMovingTheViewport(int width, int height, double scale, string locale)
    {
        var previous = Language.Culture;
        MainWindow? window = null;
        try
        {
            Language.Culture = CultureInfo.GetCultureInfo(locale);
            var tools = new ToolSelectionViewModel([new ArrowTool()]);
            var model = new MainWindowViewModel(new DocumentService(), tools);
            var world = new World(800, 1000, "GPS")
            {
                Tiles = new Tile[1000, 800], GroundLevel = 150, RockLevel = 300
            };
            var doc = new DocumentViewModel(world, tools, tools.TilePicker);
            model.ReplaceDocument(doc);
            window = new MainWindow { DataContext = model, Width = width, Height = height };
            var host = window.FindControl<ContentControl>("GameHost")!;
            host.ContentTemplate = new FuncDataTemplate<DocumentViewModel>((_, _) => new Border());
            window.Show();
            window.SetRenderScaling(scale);
            doc.CursorTileCoordinate = new(500, 150);
            window.UpdateLayout();
            var gps = window.FindControl<TextBox>("DepthText")!;
            var bounds = host.Bounds;
            var origin = host.TranslatePoint(default, window);
            var gpsBounds = gps.Bounds;

            doc.CursorTileCoordinate = new(0, 790);
            window.UpdateLayout();
            var expected = new MouseTile();
            expected.UpdateDepth(0, 790, 1000, 800, 150, 300);
            await Assert.That(gps.Text).IsEqualTo(expected.DepthText);
            var scroll = gps.GetVisualDescendants().OfType<ScrollViewer>().First();
            await Assert.That(scroll.Viewport.Width).IsGreaterThan(0);
            await Assert.That(scroll.Extent.Width).IsLessThanOrEqualTo(scroll.Viewport.Width + 1);
            await Assert.That(gps.Bounds).IsEqualTo(gpsBounds);
            await Assert.That(host.Bounds).IsEqualTo(bounds);
            await Assert.That(host.TranslatePoint(default, window)).IsEqualTo(origin);
        }
        finally
        {
            window?.Close();
            Language.Culture = previous;
        }
    }
}
