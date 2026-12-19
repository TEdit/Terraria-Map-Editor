using TEdit.Editor.Edits;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit.Terraria.Objects;
using TEdit.ViewModel;
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Inspect;
using TEdit5.Views;
using TEdit5.Views.Inspect;

namespace TEdit5.Tests.Inspect;

public class CompactInspectionTests
{
    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments("en", 408)]
    [Arguments("de-DE", 300)]
    public async Task WheelReachesEveryChestAndSearchResultWithoutMovingTheEditor(string locale, int findWidth)
    {
        var previous = Language.Culture;
        Language.Culture = CultureInfo.GetCultureInfo(locale);
        var window = new MainWindow { Width = 800, Height = 500 };
        try
        {
            var tools = ((App)Application.Current!).Services.GetRequiredService<ToolSelectionViewModel>();
            var model = new MainWindowViewModel(new DocumentService(), tools, new EditorPreferences());
            var world = new World(100, 100, "Test") { Tiles = new Tile[100, 100] };
            var doc = new DocumentViewModel(world, tools, tools.TilePicker);
            var id = doc.Inspection.FindPicker.Rows.First().Choice.Id;
            for (int i = 0; i < 8; i++)
            {
                var chest = new Chest(10 + 3 * i, 10, $"Chest {i}");
                chest.Items[0] = new Item(1, id);
                world.Chests.Add(chest);
                world.Tiles[chest.X, chest.Y] = new Tile { IsActive = true, Type = 21 };
            }
            model.ReplaceDocument(doc);
            doc.SetFocusHandler((_, _) => { });
            window.DataContext = model;
            window.FindControl<ContentControl>("GameHost")!.ContentTemplate =
                new FuncDataTemplate<DocumentViewModel>((_, _) => new Border());
            window.Show();
            window.SetRenderScaling(1.25);
            var bar = window.FindControl<ActivityBar>("SidebarView")!;
            var column = window.FindControl<Grid>("Workspace")!.ColumnDefinitions[2];

            void Layout()
            {
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }

            void Click(Control control)
            {
                var point = control.TranslatePoint(new Point(10, 10), window)!.Value;
                window.MouseMove(point);
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
                Layout();
            }

            void CheckSteps(ListBox list)
            {
                var point = list.TranslatePoint(new Point(12, 10), window)!.Value;
                window.MouseMove(point);
                for (int step = 0; step <= 14; step++)
                {
                    int index = step <= 7 ? step : 14 - step;
                    if (step > 0)
                    {
                        window.MouseWheel(point, new Vector(0, step <= 7 ? -1 : 1));
                        Layout();
                    }
                    var row = list.ContainerFromIndex(index).ShouldNotBeNull();
                    var y = row.TranslatePoint(default, list)!.Value.Y;
                    y.ShouldBeGreaterThanOrEqualTo(-0.5);
                    (y + row.Bounds.Height).ShouldBeLessThanOrEqualTo(list.Bounds.Height + 0.5);
                    var top = row.TranslatePoint(default, bar)!.Value.Y;
                    (top + row.Bounds.Height).ShouldBeLessThanOrEqualTo(bar.Bounds.Height + 0.5);
                }
            }

            doc.Inspection.OpenObject(world.Chests[0]);
            model.Sidebar.Open(SidebarTab.SpecialTiles);
            column.Width = new GridLength(408);
            Layout();
            var targets = bar.GetVisualDescendants().OfType<ListBox>().Single(l => l.ItemsSource is ObjectTarget[]);
            var name = bar.GetVisualDescendants().OfType<TextBox>().Single(b => b.Text == "Chest 0");
            name.Text = "Unsaved";
            var origin = name.TranslatePoint(default, bar);
            CheckSteps(targets);
            targets.SelectedIndex.ShouldBe(0);
            name.Text.ShouldBe("Unsaved");
            name.TranslatePoint(default, bar).ShouldBe(origin);

            model.Sidebar.Open(SidebarTab.Find);
            column.Width = new GridLength(findWidth);
            Layout();
            var picker = bar.GetVisualDescendants().OfType<QueryPicker>().Single();
            var choices = picker.GetVisualDescendants().OfType<ListBox>().Single(l => l.ItemsSource is QueryRow[]);
            var options = bar.GetVisualDescendants().OfType<CheckBox>().Where(c => c.Content is string).ToArray();
            options.Length.ShouldBe(3);
            var points = options.Select(c => c.TranslatePoint(default, bar)).ToArray();
            Click(choices.GetVisualDescendants().OfType<CheckBox>().First());
            Click(bar.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == Language.find_search_world));
            for (int i = 0; i < 100 && doc.Inspection.Results.Rows.Count == 0; i++) await Task.Delay(10);
            Layout();
            doc.Inspection.Results.Rows.Count.ShouldBe(8);
            var hits = bar.GetVisualDescendants().OfType<ListBox>().Single(l => l.ItemsSource == doc.Inspection.Results.Rows);
            CheckSteps(choices);
            CheckSteps(hits);
            options.Select(c => c.TranslatePoint(default, bar)).ShouldBe(points);
            foreach (var option in options)
            {
                var center = option.TranslatePoint(new Point(10, 10), window)!.Value;
                ((Visual)window.InputHitTest(center)!).GetSelfAndVisualAncestors().ShouldContain(option);
            }

            column.Width = new GridLength(300);
            Layout();
            var categories = picker.GetVisualDescendants().OfType<ComboBox>().Single();
            categories.SelectedIndex = 1;
            Layout();
            column.Width = new GridLength(408);
            Layout();
            picker.FindControl<ListBox>("Categories")!.SelectedIndex.ShouldBe(1);
            doc.Inspection.FindPicker.Count.ShouldBe(1);
        }
        finally
        {
            window.Close();
            Language.Culture = previous;
        }
    }
}
