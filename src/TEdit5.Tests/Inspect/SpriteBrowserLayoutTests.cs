using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TEdit.Terraria;
using TEdit.ViewModel;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Inspect;
using TEdit5.Views;
using TEdit5.Views.Inspect;

namespace TEdit5.Tests.Inspect;

public class SpriteBrowserLayoutTests
{
    private static SpriteBrowserViewModel CreateBrowser() => new(new World(32, 32, "Sprites")
    {
        Tiles = new Tile[32, 32]
    }) { ThumbnailSize = 64 };

    private static void Layout(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments(358, 720, 1.0)]
    [Arguments(228, 340, 1.5)]
    public async Task GridsWrapAndScrollIndependentlyAndSearchReturnsToTheFirstResult(int width, int height, double dpi)
    {
        var vm = CreateBrowser();
        // Banners exceed even a full desktop viewport, unlike the smaller chest collection.
        vm.SelectedSheet = vm.Sheets.First(s => s.Tile == 91);
        var browser = new SpriteBrowser { DataContext = vm };
        var window = new Window { Width = width, Height = height, Content = browser };
        try
        {
            window.Show();
            window.SetRenderScaling(dpi);
            Layout(window);
            var sheets = browser.FindControl<ListBox>("SheetList")!;
            var styles = browser.FindControl<ListBox>("StyleList")!;
            if (height >= 720) await Assert.That(sheets.Bounds.Height).IsEqualTo(350);
            await Assert.That(sheets.GetRealizedContainers().Count() < sheets.ItemCount).IsTrue();
            await Assert.That(styles.GetRealizedContainers().Count() < styles.ItemCount).IsTrue();
            var first = styles.ContainerFromIndex(0)!;
            await Assert.That(first.Bounds.Y).IsEqualTo(styles.ContainerFromIndex(1)!.Bounds.Y);
            await Assert.That(AutomationProperties.GetName(first)).Contains(vm.Styles[0].LocalizedName);
            var initialStyleWidth = first.Bounds.Width;
            var hover = styles.TranslatePoint(new Point(12, 10), window)!.Value;
            var initialSheetOffset = sheets.Scroll!.Offset;
            window.MouseMove(hover);
            window.MouseWheel(hover, new Vector(0, -1));
            Layout(window);
            await Assert.That(styles.Scroll!.Offset.Y).IsGreaterThan(0);
            await Assert.That(sheets.Scroll.Offset).IsEqualTo(initialSheetOffset);
            styles.ScrollIntoView(0);
            Layout(window);
            browser.FindControl<Slider>("SizeSlider")!.Value = 32;
            Layout(window);
            await Assert.That(styles.ContainerFromIndex(0)!.Bounds.Width).IsEqualTo(initialStyleWidth);
            await Assert.That(sheets.ContainerFromIndex(sheets.SelectedIndex)!.Bounds.Width).IsBetween(38, 42);

            sheets.ScrollIntoView(sheets.ItemCount - 1);
            Layout(window);
            await Assert.That(sheets.Scroll!.Offset.Y > 0).IsTrue();
            await Assert.That(styles.Scroll!.Offset.Y).IsEqualTo(0);
            double offset = sheets.Scroll.Offset.Y;
            styles.ScrollIntoView(styles.ItemCount - 1);
            Layout(window);
            await Assert.That(styles.Scroll.Offset.Y > 0).IsTrue();
            await Assert.That(sheets.Scroll.Offset.Y).IsEqualTo(offset);
            foreach (var list in new[] { sheets, styles })
            {
                var last = list.ContainerFromIndex(list.ItemCount - 1)!;
                var y = last.TranslatePoint(default, list)!.Value.Y;
                await Assert.That(y + last.Bounds.Height).IsBetween(1, list.Bounds.Height + 1);
            }
            browser.FindControl<TextBox>("Search")!.Text = "Chest";
            Layout(window);
            await Assert.That(sheets.Scroll.Offset.Y).IsEqualTo(0);
            await Assert.That(styles.Scroll.Offset.Y).IsEqualTo(0);
            await Assert.That(sheets.ContainerFromIndex(0)).IsNotNull();
            await Assert.That(sheets.ItemCount < vm.AllSheets.Count).IsTrue();
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task ArrowNavigationMovesBetweenColumnsAndKeepsFocusedRowsVisible()
    {
        var vm = CreateBrowser();
        var browser = new SpriteBrowser { DataContext = vm };
        var window = new Window { Width = 358, Height = 400, Content = browser };
        try
        {
            window.Show();
            Layout(window);
            var sheets = browser.FindControl<ListBox>("SheetList")!;
            var first = sheets.ContainerFromIndex(0)!;
            var columns = sheets.GetRealizedContainers().Count(c => c.Bounds.Y == first.Bounds.Y);
            await Assert.That(columns > 1).IsTrue();
            window.MouseMove(first.TranslatePoint(new Point(10, 10), window)!.Value, RawInputModifiers.None);
            await Assert.That(first.IsPointerOver).IsTrue();
            sheets.SelectedIndex = 0;
            first.Focus();
            void Arrow(PhysicalKey key)
            {
                window.KeyPressQwerty(key, RawInputModifiers.None);
                window.KeyReleaseQwerty(key, RawInputModifiers.None);
                Layout(window);
            }
            Arrow(PhysicalKey.ArrowRight);
            await Assert.That(sheets.SelectedIndex).IsEqualTo(1);
            Arrow(PhysicalKey.ArrowDown);
            await Assert.That(sheets.SelectedIndex).IsEqualTo(1 + columns);
            Arrow(PhysicalKey.ArrowDown);
            await Assert.That(sheets.SelectedIndex).IsEqualTo(1 + 2 * columns);
            await Assert.That(sheets.Scroll!.Offset.Y > 0).IsTrue();
            await Assert.That(sheets.ContainerFromIndex(sheets.SelectedIndex)!.IsKeyboardFocusWithin).IsTrue();
            await Assert.That(vm.SelectedSheet).IsSameReferenceAs(vm.Sheets[sheets.SelectedIndex]);
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task ShortSidebarReachesStylePaneAndRestoresIndependentScrollOnExpand()
    {
        var tools = new ToolSelectionViewModel([]);
        using var document = new DocumentViewModel(CreateBrowser().World!, tools, tools.TilePicker);
        var sidebar = new SidebarViewModel(new());
        sidebar.SetWorld(document);
        sidebar.Open(SidebarTab.Sprites);
        var rail = new ActivityBar { DataContext = sidebar };
        var window = new Window { Width = 408, Height = 240, Content = rail };
        try
        {
            window.Show();
            Layout(window);
            var browser = rail.GetVisualDescendants().OfType<SpriteBrowser>().Single();
            var outer = browser.FindAncestorOfType<ScrollViewer>()!;
            var vm = (SpriteBrowserViewModel)browser.DataContext!;
            vm.SelectedSheet = vm.Sheets.Single(s => s.Tile == 5);
            Layout(window);
            await Assert.That(outer.Extent.Height > outer.Viewport.Height).IsTrue();
            var sheets = browser.FindControl<ListBox>("SheetList")!;
            var point = sheets.TranslatePoint(new Point(12, 10), window)!.Value;
            sheets.ScrollIntoView(sheets.ItemCount - 1);
            Layout(window);
            window.MouseMove(point);
            window.MouseWheel(point, new Vector(0, -1));
            Layout(window);
            await Assert.That(outer.Offset.Y).IsGreaterThan(0);
            outer.ScrollToEnd();
            Layout(window);
            var styles = browser.FindControl<ListBox>("StyleList")!;
            var bottom = styles.TranslatePoint(new Point(0, styles.Bounds.Height), window)!.Value.Y;
            await Assert.That(bottom).IsBetween(1, window.Bounds.Height + 1);
            await Assert.That(styles.Scroll!.Extent.Height > styles.Scroll.Viewport.Height).IsTrue();
            window.Height = 540;
            Layout(window);
            await Assert.That(outer.Offset.Y).IsEqualTo(0);
            await Assert.That(outer.Extent.Height <= outer.Viewport.Height).IsTrue();
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task SplitterKeepsBothListsAndBiomeControlsReachable()
    {
        var vm = CreateBrowser();
        vm.SelectedSheet = vm.Sheets.Single(s => s.Tile == 5);
        var browser = new SpriteBrowser { DataContext = vm };
        var window = new Window { Width = 228, Height = 390, Content = browser };
        try
        {
            window.Show();
            window.SetRenderScaling(1.5);
            Layout(window);
            var sheets = browser.FindControl<ListBox>("SheetList")!;
            var styles = browser.FindControl<ListBox>("StyleList")!;
            var biome = browser.FindControl<ComboBox>("BiomeSelection")!;
            var splitter = browser.GetVisualDescendants().OfType<GridSplitter>().Single();
            vm.AutoBiome = false;
            await Assert.That(biome.IsEffectivelyVisible && biome.IsEnabled).IsTrue();
            await Assert.That(biome.Bounds.Width > 40 && biome.ItemCount > 1).IsTrue();
            foreach (var distance in new[] { -300, 200 })
            {
                var initialHeight = sheets.Bounds.Height;
                var start = splitter.TranslatePoint(new Point(20, 3), window)!.Value;
                window.MouseDown(start, MouseButton.Left);
                window.MouseMove(start + new Vector(0, distance), RawInputModifiers.LeftMouseButton);
                window.MouseUp(start + new Vector(0, distance), MouseButton.Left);
                Layout(window);
                await Assert.That(sheets.Bounds.Height >= 79 && styles.Bounds.Height >= 63).IsTrue();
                await Assert.That(sheets.Bounds.Height > initialHeight).IsEqualTo(distance > 0);
                var bottom = styles.TranslatePoint(new Point(0, styles.Bounds.Height), browser)!.Value.Y;
                await Assert.That(bottom <= browser.Bounds.Height).IsTrue();
            }
        }
        finally { window.Close(); }
    }
}
