using TEdit.Editor.Search;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit.ViewModel;
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Inspect;
using TEdit5.Views;
using TEdit5.Views.Inspect;
using TEdit5.Views.Scripting;
using TEdit5.Views.Tools;

namespace TEdit5.Tests.Tools;

public class SidebarLayoutTests
{
    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments(800, 500, 1.25, "de-DE")]
    [Arguments(800, 500, 1.25, "en")]
    [Arguments(1280, 800, 1, "en")]
    public async Task SwitchingToolsAndPanesKeepsNestedControlsReachable(int width, int height, double scale, string locale)
    {
        var old = Language.Culture;
        Language.Culture = CultureInfo.GetCultureInfo(locale);
        var window = new MainWindow { Width = width, Height = height };
        try
        {
            var tools = ((App)Application.Current!).Services.GetRequiredService<ToolSelectionViewModel>();
            var model = new MainWindowViewModel(new DocumentService(), tools, new EditorPreferences());
            var world = new World(100, 100, "Test") { Tiles = new Tile[100, 100] };
            var document = new DocumentViewModel(world, tools, tools.TilePicker);
            model.ReplaceDocument(document);
            window.DataContext = model;
            window.FindControl<ContentControl>("GameHost")!.ContentTemplate = new FuncDataTemplate<DocumentViewModel>((_, _) => new Border());
            window.Show();
            window.SetRenderScaling(scale);
            var column = window.FindControl<Grid>("Workspace")!.ColumnDefinitions[2];
            var sidebar = window.FindControl<ActivityBar>("SidebarView")!;
            void Drag(GridSplitter splitter, Vector delta)
            {
                var start = splitter.TranslatePoint(new Point(2, 3), window)!.Value;
                var end = start + delta;
                window.MouseDown(start, MouseButton.Left);
                window.MouseMove(end);
                window.MouseUp(end, MouseButton.Left);
                window.UpdateLayout();
            }

            void Wheel(Control target, int delta, int y = 6)
            {
                var zoom = document.Zoom;
                var point = target.TranslatePoint(new Point(24, y), window)!.Value;
                window.MouseMove(point);
                window.MouseWheel(point, new Vector(0, delta));
                window.UpdateLayout();
                document.Zoom.ShouldBe(zoom);
            }

            void CheckList(ListBox list, ScrollViewer outer)
            {
                var inner = list.GetVisualDescendants().OfType<ScrollViewer>().First();
                inner.ScrollToHome();
                window.UpdateLayout();
                var before = outer.Offset;
                Wheel(list, 1);
                outer.Offset.ShouldBe(before);
                Wheel(list, -1);
                inner.Offset.Y.ShouldBeGreaterThan(0);
                outer.Offset.ShouldBe(before);
                inner.ScrollToEnd();
                window.UpdateLayout();
                Wheel(list, -1);
                outer.Offset.ShouldBe(before);
            }

            void Open(SidebarTab tab, int panelWidth)
            {
                model.Sidebar.Open(tab);
                column.Width = new GridLength(panelWidth);
                window.UpdateLayout();
                Math.Abs(sidebar.Bounds.Width - panelWidth).ShouldBeLessThan(1);
            }

            tools.SelectTool("Pencil");
            Open(SidebarTab.Palette, 408);
            var palette = sidebar.GetVisualDescendants().OfType<PaletteView>().Single();
            var tabs = palette.GetVisualDescendants().OfType<TabControl>().First();
            var shellDivider = window.FindControl<GridSplitter>("Splitter")!;
            var initialWidth = palette.Bounds.Width;
            Drag(shellDivider, new Vector(-50, 0));
            palette.Bounds.Width.ShouldBeGreaterThan(initialWidth + 40);
            Drag(shellDivider, new Vector(50, 0));
            Math.Abs(initialWidth - palette.Bounds.Width).ShouldBeLessThan(2);
            foreach (var tab in new[] { 0, 1 })
            {
                tabs.SelectedIndex = tab;
                window.UpdateLayout();
                var pickers = palette.GetVisualDescendants().OfType<TabbedMaterialPicker>().ToArray();
                await Assert.That(pickers.Length).IsEqualTo(2);
                var pane = pickers[0].FindAncestorOfType<ScrollViewer>()!;
                var lists = pickers.Select(p => p.GetVisualDescendants().OfType<ListBox>().Single()).ToArray();
                await Assert.That(lists[0].Bounds.Height).IsEqualTo(lists[1].Bounds.Height);
                pane.ScrollToHome();
                window.UpdateLayout();
                foreach (var list in lists)
                {
                    var first = list.GetRealizedContainers().First();
                    var top = first.TranslatePoint(default, pane)!.Value.Y;
                    top.ShouldBeGreaterThanOrEqualTo(-1);
                    (top + first.Bounds.Height).ShouldBeLessThanOrEqualTo(pane.Viewport.Height + 1);
                }
                var wall = lists[1].GetVisualDescendants().OfType<ScrollViewer>().First();
                var wallOffset = wall.Offset;
                CheckList(lists[0], pane);
                wall.Offset.ShouldBe(wallOffset);
                CheckList(lists[1], pane);
                Wheel(pane, -1, 2);
                if (pane.Extent.Height > pane.Viewport.Height + 1)
                    await Assert.That(pane.Offset.Y).IsGreaterThan(0);
                pane.ScrollToEnd();
                window.UpdateLayout();
                await Assert.That(Math.Abs(pane.Offset.Y + pane.Viewport.Height - pane.Extent.Height)).IsLessThan(1.1);
            }

            tools.SelectTool("Brush");
            foreach (var tab in new[] { SidebarTab.Filter, SidebarTab.Find })
            {
                Open(tab, 300);
                var picker = sidebar.GetVisualDescendants().OfType<QueryPicker>().Single();
                var categories = picker.FindControl<ListBox>("Categories")!;
                var rows = picker.GetVisualDescendants().OfType<ListBox>().Single(x => x != categories);
                await Assert.That(rows.Bounds.Height).IsGreaterThanOrEqualTo(32);
                foreach (var item in categories.GetRealizedContainers())
                {
                    var origin = item.TranslatePoint(default, categories)!.Value;
                    (origin.X + item.Bounds.Width).ShouldBeLessThanOrEqualTo(categories.Bounds.Width + 1);
                    (origin.Y + item.Bounds.Height).ShouldBeLessThanOrEqualTo(categories.Bounds.Height + 1);
                }
                if (tab == SidebarTab.Find)
                {
                    var outer = picker.FindAncestorOfType<ScrollViewer>()!;
                    CheckList(rows, outer);
                    var search = sidebar.GetVisualDescendants().OfType<Button>().Single(b =>
                        AutomationProperties.GetName(b) == Language.find_search_world);
                    var top = search.TranslatePoint(default, sidebar)!.Value.Y;
                    document.Inspection.Results = new(Enumerable.Range(0, 100)
                        .Select(i => new WorldMatch("Stone", "Tile", i, 0, null)).ToList(), 100);
                    window.UpdateLayout();
                    var results = sidebar.GetVisualDescendants().OfType<ListBox>().Single(l => l.ItemsSource == document.Inspection.Results.Rows);
                    results.TranslatePoint(default, sidebar)!.Value.Y.ShouldBeGreaterThan(top);
                    CheckList(results, outer);
                    search.TranslatePoint(default, sidebar)!.Value.Y.ShouldBe(top);
                    continue;
                }
                var actions = sidebar.GetVisualDescendants().OfType<ScrollViewer>().Single(v => v.Content is StackPanel);
                CheckList(rows, actions);
                var row = ((DockPanel)actions.Parent!).Children.OfType<Grid>().Single();
                var y = row.TranslatePoint(default, sidebar)!.Value.Y;
                (y + row.Bounds.Height).ShouldBeLessThanOrEqualTo(sidebar.Bounds.Height + 1);
                actions.ScrollToEnd();
                window.UpdateLayout();
                row.TranslatePoint(default, sidebar)!.Value.Y.ShouldBe(y);
                await Assert.That(Math.Abs(actions.Offset.Y + actions.Viewport.Height - actions.Extent.Height)).IsLessThan(1.1);
            }

            Open(SidebarTab.Scripting, 408);
            var script = sidebar.GetVisualDescendants().OfType<ScriptingPanel>().Single();
            script.GetVisualDescendants().OfType<ToggleButton>().First(b => Equals(b.Content, Language.scripting_api)).IsChecked = true;
            window.UpdateLayout();
            var divider = script.GetVisualDescendants().OfType<GridSplitter>().Single();
            var output = script.FindControl<TextBox>("OutputLog")!;
            var editor = script.FindControl<TextBox>("CodeEditor")!;
            var api = script.GetVisualDescendants().OfType<Expander>().First();
            api.IsExpanded = true;
            window.UpdateLayout();
            var apiScroll = api.FindAncestorOfType<ScrollViewer>()!;
            if (height >= 800)
            {
                apiScroll.TranslatePoint(default, script)!.Value.Y.ShouldBeGreaterThan(editor.Bounds.Bottom);
                output.Bounds.Height.ShouldBeGreaterThan(160);
            }
            Wheel(apiScroll, -1);
            apiScroll.Offset.Y.ShouldBeGreaterThan(0);
            var apiOffset = apiScroll.Offset;
            var longLog = string.Join(Environment.NewLine, Enumerable.Range(0, 80));
            output.Text = longLog;
            window.UpdateLayout();
            var outputScroll = output.GetVisualDescendants().OfType<ScrollViewer>().First();
            outputScroll.ScrollToHome();
            window.UpdateLayout();
            Wheel(output, -1);
            outputScroll.Offset.Y.ShouldBeGreaterThan(0);
            apiScroll.Offset.ShouldBe(apiOffset);
            foreach (var change in new[] { 250, -250 })
            {
                var start = divider.TranslatePoint(new Point(20, 3), window)!.Value;
                Drag(divider, new Vector(0, change));
                if (height >= 800)
                    Math.Abs(divider.TranslatePoint(new Point(20, 3), window)!.Value.Y - start.Y).ShouldBeGreaterThan(50);
                apiScroll.Bounds.Height.ShouldBeGreaterThan(20);
                editor.Bounds.Height.ShouldBeGreaterThan(25);
                var top = divider.TranslatePoint(default, script)!.Value.Y;
                (apiScroll.TranslatePoint(default, script)!.Value.Y + apiScroll.Bounds.Height).ShouldBeLessThanOrEqualTo(top);
                (output.TranslatePoint(default, script)!.Value.Y + output.Bounds.Height).ShouldBeLessThanOrEqualTo(script.Bounds.Height + 1);
            }
        }
        finally
        {
            window.Close();
            Language.Culture = old;
        }
    }
}
