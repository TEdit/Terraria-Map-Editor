using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using TEdit.Editor;
using TEdit.Editor.Search;
using TEdit.Properties;
using TEdit5.Controls.WorldRenderEngine;
using TEdit5.ViewModels.Inspect;
using TEdit.Terraria;
using TEdit.ViewModel;
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit5.Views;
using TEdit5.Views.Tools;

namespace TEdit5.Tests.Tools;

public class PaletteTests
{
    [Test, TestExecutor<HeadlessExecutor>]
    public void ReattachingAfterMasksAreClearedDoesNotResumePreview()
    {
        var tools = new ToolSelectionViewModel([]);
        using var doc = new DocumentViewModel(new World(32, 32, "Test") { Tiles = new Tile[32, 32] }, tools, tools.TilePicker);
        tools.Document = doc;
        tools.MaskSettings.TileMaskMode = MaskMode.Match;
        doc.ShowMaskPreview = true;
        tools.Document = null;
        tools.ClearMasks();
        tools.Document = doc;
        doc.ShowMaskPreview.ShouldBeFalse();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void MaskPreviewTracksLiveTilesAndSelectionAndRestoresTheFilter()
    {
        var world = new World(32, 32, "Test") { Tiles = new Tile[32, 32], Version = WorldConfiguration.CompatibleVersion };
        var tools = new ToolSelectionViewModel([]);
        using var doc = new DocumentViewModel(world, tools, tools.TilePicker);
        tools.Document = doc;
        tools.TilePicker.WallStyleActive = false;
        doc.Inspection.Filter = new(new([new(QueryCategory.Walls, 3, "wall")]), true, .6, .75, FilterBackground.Normal, 0, false);
        doc.Inspection.IsFilterEnabled = true;
        var original = ViewportMask.From(doc);
        var palette = new PaletteView { DataContext = tools };
        var strip = new PaintOptionsView { DataContext = tools };
        var window = new Window { Width = 1350, Height = 770, Content = new StackPanel
        {
            Children = { strip, new Border { Width = 358, Height = 610, Child = palette } }
        } };
        try
        {
            window.Show();
            palette.GetVisualDescendants().OfType<TabControl>().Single().SelectedIndex = 1;
            window.UpdateLayout();
            var button = palette.FindControl<ToggleButton>("MaskPreview")!;
            var inline = strip.FindControl<ToggleButton>("MaskPreview")!;
            button.IsEnabled.ShouldBeFalse();
            tools.MaskSettings.WallMaskValue = 2;
            tools.MaskSettings.WallMaskMode = MaskMode.Match;
            button.IsEnabled.ShouldBeTrue();
            doc.ShowMaskPreview.ShouldBeFalse();
            var point = button.TranslatePoint(new Point(10, 10), window)!.Value;
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            window.UpdateLayout();
            inline.IsChecked.ShouldBe(true);
            var preview = ViewportMask.From(doc);
            preview.IsDarken.ShouldBeTrue();
            preview.Filter.ShouldBeNull();
            preview.IsMasked(world, 4, 4).ShouldBeTrue();
            world.Tiles[4, 4].Wall = 2;
            preview.IsMasked(world, 4, 4).ShouldBeFalse();
            doc.Selection.SetRectangle(new(1, 1), new(3, 3));
            preview.IsMasked(world, 4, 4).ShouldBeTrue();
            doc.Selection.IsActive = false;
            tools.MaskSettings.WallMaskValue = 4;
            preview.IsMasked(world, 4, 4).ShouldBeTrue();
            inline.IsChecked = false;
            ViewportMask.From(doc).ShouldBe(original);
            button.IsChecked = true;
            tools.ClearMasks();
            doc.ShowMaskPreview.ShouldBeFalse();
            ViewportMask.From(doc).ShouldBe(original);
            doc.UndoManager.History.ShouldBeEmpty();
            doc.IsModified.ShouldBeFalse();
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void ActiveWallMaskRemainsVisibleWhenOnlyTilesAreEnabled()
    {
        var tools = new ToolSelectionViewModel([]);
        tools.TilePicker.PaintMode = PaintMode.TileAndWall;
        tools.TilePicker.TileStyleActive = true;
        tools.TilePicker.Tile = 40;
        tools.TilePicker.WallStyleActive = false;
        tools.TilePicker.Wall = 2;
        tools.MaskSettings.TileMaskMode = MaskMode.Off;
        tools.MaskSettings.WallMaskMode = MaskMode.Match;
        tools.MaskSettings.WallMaskValue = 2;
        var strip = new PaintOptionsView { DataContext = tools };
        var window = new Window { Content = strip, Width = 1350, Height = 150 };
        try
        {
            window.Show();
            window.UpdateLayout();
            var masks = strip.GetVisualDescendants().OfType<ToolOptions>().Where(c => c.SelectedItem is MaskMode).ToArray();
            var wall = masks.Single(c => Equals(ToolTip.GetTip(c), Language.palette_wall_hint));
            var tile = masks.Single(c => Equals(ToolTip.GetTip(c), Language.palette_tile_hint));
            tile.Classes.Contains("activeMask").ShouldBeFalse();
            wall.BorderThickness.ShouldBe(new Thickness(2));
            wall.SelectedItem = MaskMode.Off;
            wall.Classes.Contains("activeMask").ShouldBeFalse();
            tools.MaskSettings.WallMaskMode.ShouldBe(MaskMode.Off);
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments(1.0)]
    [Arguments(1.25)]
    public async Task CompactListsShowEveryMaterialAndKeepTheParentAtRest(double scale)
    {
        var tools = ((App)Application.Current!).Services.GetRequiredService<ToolSelectionViewModel>();
        using var model = new MainWindowViewModel(new DocumentService(), tools);
        var world = new World(32, 32, "Test") { Tiles = new Tile[32, 32], Version = WorldConfiguration.CompatibleVersion };
        model.ReplaceDocument(new DocumentViewModel(world, tools, tools.TilePicker));
        var window = new MainWindow { DataContext = model, Width = 800, Height = 500 };
        window.FindControl<ContentControl>("GameHost")!.ContentTemplate = new FuncDataTemplate<DocumentViewModel>((_, _) => new Border());
        try
        {
            window.Show();
            window.SetRenderScaling(scale);
            tools.SelectTool("Brush");
            model.Sidebar.Open(SidebarTab.Palette);
            window.FindControl<Grid>("Workspace")!.ColumnDefinitions[2].Width = new GridLength(408);
            window.UpdateLayout();
            var palette = window.GetVisualDescendants().OfType<PaletteView>().Single();
            var tabs = palette.GetVisualDescendants().OfType<TabControl>().Single();
            foreach (var tab in new[] { 0, 1 })
            {
                tabs.SelectedIndex = tab;
                window.UpdateLayout();
                var pickers = palette.GetVisualDescendants().OfType<TabbedMaterialPicker>().ToArray();
                await Assert.That(pickers.Length).IsEqualTo(2);
                foreach (var picker in pickers)
                {
                    var pane = picker.FindAncestorOfType<ScrollViewer>()!;
                    var list = picker.GetVisualDescendants().OfType<ListBox>().Single();
                    var inner = list.GetVisualDescendants().OfType<ScrollViewer>().First();
                    pane.ScrollToHome();
                    inner.ScrollToHome();
                    window.UpdateLayout();
                    var point = list.TranslatePoint(new Point(10, 10), window)!.Value;
                    int selected = picker.SelectedId;
                    void Wheel(int amount)
                    {
                        window.MouseWheel(point, new Vector(0, amount));
                        window.UpdateLayout();
                        picker.SelectedId.ShouldBe(selected);
                        pane.Offset.Y.ShouldBe(0);
                    }
                    void Visible(int i)
                    {
                        var row = list.ContainerFromIndex(i).ShouldNotBeNull();
                        double top = row.TranslatePoint(default, pane)!.Value.Y;
                        top.ShouldBeGreaterThanOrEqualTo(-1);
                        (top + row.Bounds.Height).ShouldBeLessThanOrEqualTo(pane.Viewport.Height + 1);
                        double y = row.TranslatePoint(default, inner)!.Value.Y;
                        y.ShouldBeGreaterThanOrEqualTo(-1);
                        (y + row.Bounds.Height).ShouldBeLessThanOrEqualTo(inner.Viewport.Height + 1);
                    }
                    Visible(0);
                    for (int i = 1; i <= 6; i++) { Wheel(-1); Visible(i); }
                    for (int i = 5; i >= 0; i--) { Wheel(1); Visible(i); }
                    Wheel(1);
                    inner.ScrollToEnd();
                    window.UpdateLayout();
                    Wheel(-1);
                    Visible(list.ItemCount - 1);
                }
            }
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task GoldToPlatinumChangesOnlyTheEnabledTargetAcrossDifferentWalls()
    {
        var world = new World(32, 32, "Test") { Tiles = new Tile[32, 32], Version = WorldConfiguration.CompatibleVersion };
        var tools = new ToolSelectionViewModel([]);
        using var doc = new DocumentViewModel(world, tools, tools.TilePicker);
        tools.Document = doc;
        var picker = tools.TilePicker;
        picker.PaintMode = PaintMode.TileAndWall;
        picker.TileStyleActive = picker.WallStyleActive = true;
        picker.Tile = 169;
        picker.Wall = 4;
        picker.WallPaintActive = picker.EnableWallCoating = picker.BrickStyleActive = picker.ExtrasActive = false;
        tools.MaskSettings.MaskPreset = MaskPreset.ExactMatch;
        tools.MaskSettings.TileMaskMode = MaskMode.Match;
        tools.MaskSettings.TileMaskValue = 8;
        tools.MaskSettings.WallMaskMode = MaskMode.Off;
        var first = new Tile { Type = 8, IsActive = true, Wall = 1, WallColor = 10, InvisibleWall = true, FullBrightWall = true };
        var second = first;
        second.Wall = 7;
        var other = first;
        other.Type = 6;
        world.Tiles[4, 4] = first;
        world.Tiles[5, 4] = second;
        world.Tiles[6, 4] = other;
        var palette = new PaletteView { DataContext = tools };
        var window = new Window { Content = palette, Width = 358, Height = 610 };
        try
        {
            window.Show();
            void Click(Control control)
            {
                var point = control.TranslatePoint(new Point(12, 10), window)!.Value;
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }
            var summary = palette.FindControl<TextBlock>("Targets")!;
            summary.Text!.ShouldContain(Language.tool_paint_wall_title);
            var wall = palette.GetVisualDescendants().OfType<ToggleSwitch>()
                .First(toggle => Equals(toggle.OnContent, Language.tool_paint_wall_title));
            Click(wall);
            picker.WallStyleActive.ShouldBeFalse();
            summary.Text.ShouldBe(string.Format(Language.palette_changes, Language.tool_paint_tile_title));
            palette.GetVisualDescendants().OfType<TabControl>().Single().SelectedIndex = 1;
            window.UpdateLayout();
            var sampler = palette.GetVisualDescendants().OfType<ToolOptions>().Single(c => c.SelectedItem is MaskPreset);
            sampler.SelectedItem.ShouldBe(MaskPreset.ExactMatch);
            Click(palette.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, Language.palette_replace_all)));
            for (int i = 0; i < 100 && doc.UndoManager.History.Count == 0; i++) await Task.Delay(10);
            await Assert.That(doc.UndoManager.History.Count).IsEqualTo(1);
            foreach (var (index, before) in new[] { (4, first), (5, second), (6, other) })
            {
                var after = world.Tiles[index, 4];
                after.Type.ShouldBe(index == 6 ? before.Type : (ushort)169);
                after.Wall.ShouldBe(before.Wall);
                after.WallColor.ShouldBe(before.WallColor);
                after.InvisibleWall.ShouldBe(before.InvisibleWall);
                after.FullBrightWall.ShouldBe(before.FullBrightWall);
            }
            sampler.SelectedItem = MaskPreset.Off;
            tools.MaskSettings.TileMaskMode.ShouldBe(MaskMode.Match);
            tools.MaskSettings.AllMasksOff.ShouldBeFalse();
            picker.TileStyleActive = false;
            picker.IsEraser = true;
            summary.Text.ShouldBe(string.Format(Language.palette_changes, Language.common_none));
            picker.PaintMode = PaintMode.Sprites;
            picker.IsEraser = false;
            picker.WallPaintActive = picker.EnableWallCoating = true;
            summary.Text!.ShouldContain(Language.mask_section_wall_paint);
            summary.Text!.ShouldContain(Language.mask_section_wall_coatings);
        }
        finally { window.Close(); }
    }
}
