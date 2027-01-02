using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TEdit.Editor;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit.Terraria.Loaders;
using TEdit5.ViewModels;
using TEdit5.Views;
using TEdit5.Views.Tools;

namespace TEdit5.Tests.Tools;

public class MaterialPickerTests
{
    [Test]
    public void SwappingLiquidReportsEachChangeOnce()
    {
        var picker = new TilePicker { LiquidType = LiquidType.Water };
        var before = new List<LiquidType>();
        var after = new List<LiquidType>();
        picker.PropertyChanging += (_, args) =>
        {
            if (args.PropertyName == nameof(picker.LiquidType)) before.Add(picker.LiquidType);
        };
        picker.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(picker.LiquidType)) after.Add(picker.LiquidType);
        };

        picker.SwapLiquid();
        picker.SwapLiquid();
        picker.SwapLiquid();

        before.ShouldBe(new[] { LiquidType.Water, LiquidType.Lava, LiquidType.Honey });
        after.ShouldBe(new[] { LiquidType.Lava, LiquidType.Honey, LiquidType.Water });
    }

    [Test]
    [Arguments("de-DE")]
    [Arguments("ar-BH")]
    public async Task SyntheticMaterialsFollowTheEditorLanguageEvenWithAResidentCatalog(string locale)
    {
        var air = WorldConfiguration.TileBricks.Single(t => t.Id == -1);
        string original = air.LocalizedName;
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
            foreach (var kind in new[] { MaterialKind.Tile, MaterialKind.TileMask })
            {
                var choice = MaterialChoice.Catalog(kind).Single(item => item.Id == -1);
                await Assert.That(choice.Name).IsEqualTo(Language.common_air);
                await Assert.That(choice.Matches(Language.common_air)).IsTrue();
            }
            foreach (var kind in new[] { MaterialKind.Wall, MaterialKind.WallMask })
                await Assert.That(MaterialChoice.Catalog(kind).Single(item => item.Id == 0).Name).IsEqualTo(Language.wall_sky);
            await Assert.That(MaterialChoice.Catalog(MaterialKind.Paint).Single(item => item.Id == 0).Name).IsEqualTo(Language.common_none);
            await Assert.That(air.LocalizedName).IsEqualTo(original);
        }
        finally { CultureInfo.CurrentUICulture = previous; }
    }

    [Test]
    public async Task LocalizedSearchUsesSharedTerrariaNamesWithoutChangingTheHostsCatalog()
    {
        var tile = WorldConfiguration.TileBricks.Single(t => t.Id == 1);
        var store = TerrariaDataStore.Instance;
        var before = (store.CurrentLocale, tile.Name, tile.LocalizedName);
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            string locale = store.CurrentLocale == "de-DE" ? "fr-FR" : "de-DE";
            var names = LocalizationLoader.LoadLocalization(locale);
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
            string stone = names.Tiles[tile.Key!];
            var choice = MaterialChoice.Catalog(MaterialKind.Tile).Single(item => item.Id == tile.Id);
            await Assert.That(choice.Name).IsEqualTo(stone);
            await Assert.That(choice.Matches(stone)).IsTrue();
            await Assert.That(choice.Matches(tile.Name.ToUpperInvariant())).IsTrue();
            await Assert.That(choice.Matches("1")).IsTrue();
            var wall = MaterialChoice.Catalog(MaterialKind.Wall).Single(item => item.Id == 1);
            await Assert.That(wall.Name).IsEqualTo(names.Walls["Stone"]);
            await Assert.That(wall.Matches(WorldConfiguration.WallProperties.Single(item => item.Id == 1).Name)).IsTrue();
            var paint = MaterialChoice.Catalog(MaterialKind.Paint).Single(item => item.Id == 1);
            await Assert.That(paint.Name).IsEqualTo(names.Items["RedPaint"]);
            await Assert.That(paint.Matches(WorldConfiguration.PaintProperties.Single(item => item.Id == 1).Name)).IsTrue();
            await Assert.That(TerrariaDataStore.Instance).IsSameReferenceAs(store);
            await Assert.That((store.CurrentLocale, tile.Name, tile.LocalizedName)).IsEqualTo(before);
        }
        finally { CultureInfo.CurrentUICulture = previous; }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task LocalizedPickerEditsTheQueryFromResultsAndCommitsOnlyTheHighlightedRow()
    {
        var previous = CultureInfo.CurrentUICulture;
        var window = new Window { Width = 460, Height = 420 };
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
            var picker = new MaterialPicker { Kind = MaterialKind.Tile, SelectedId = 2 };
            var next = new Button { Content = Language.common_clear };
            window.Content = new StackPanel { Children = { picker, next } };
            window.Show();
            var popup = picker.Flyout.ShouldBeOfType<Flyout>();
            var panel = popup.Content.ShouldBeOfType<DockPanel>();
            var search = panel.Children.OfType<TextBox>().Single();
            var results = panel.Children.OfType<ListBox>().Single();
            MaterialChoice Highlight() => results.SelectedItem.ShouldBeOfType<MaterialChoice>();
            void Press(PhysicalKey key)
            {
                window.KeyPressQwerty(key, RawInputModifiers.None);
                window.KeyReleaseQwerty(key, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
            }

            picker.Focus();
            Press(PhysicalKey.Enter);
            search.IsFocused.ShouldBeTrue();
            Highlight().Id.ShouldBe(2);
            window.KeyTextInput("Dir");
            Press(PhysicalKey.ArrowDown);
            results.IsKeyboardFocusWithin.ShouldBeTrue();
            Press(PhysicalKey.T);
            search.IsFocused.ShouldBeTrue();
            window.KeyTextInput("t");
            Press(PhysicalKey.ArrowDown);
            Press(PhysicalKey.Space);
            search.IsFocused.ShouldBeTrue();
            window.KeyTextInput(" Blo");
            search.Text.ShouldBe("Dirt Blo");
            Press(PhysicalKey.ArrowDown);
            Press(PhysicalKey.Backspace);
            search.Text.ShouldBe("Dirt Bl");
            search.IsFocused.ShouldBeTrue();
            window.KeyTextInput("ock");
            Highlight().Id.ShouldBe(0);
            Highlight().Name.ShouldBe("Dreckblock");
            picker.SelectedId.ShouldBe(2);
            Press(PhysicalKey.Tab);
            popup.IsOpen.ShouldBeFalse();
            picker.SelectedId.ShouldBe(0);
            next.IsFocused.ShouldBeTrue();

            picker.Focus();
            Press(PhysicalKey.ArrowDown);
            results.IsKeyboardFocusWithin.ShouldBeTrue();
            results.SelectedIndex.ShouldBe(0);
            Press(PhysicalKey.ArrowDown);
            results.SelectedIndex.ShouldBe(1);
            window.KeyTextInput("Steinblock");
            Highlight().Id.ShouldBe(1);
            Press(PhysicalKey.Escape);
            popup.IsOpen.ShouldBeFalse();
            picker.SelectedId.ShouldBe(0);

            foreach (var key in new[] { PhysicalKey.Enter, PhysicalKey.Tab })
            {
                picker.Focus();
                Press(PhysicalKey.Enter);
                window.KeyTextInput("no such material");
                results.ItemCount.ShouldBe(0);
                Press(key);
                popup.IsOpen.ShouldBeFalse();
                picker.SelectedId.ShouldBe(0);
            }

            picker.Focus();
            window.KeyTextInput("Steinblock");
            search.IsFocused.ShouldBeTrue();
            Press(PhysicalKey.ArrowDown);
            Highlight().Id.ShouldBe(1);
            Press(PhysicalKey.Enter);
            await Assert.That(picker.SelectedId).IsEqualTo(1);
        }
        finally
        {
            window.Close();
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task WireToolbarAndReplacementUseRedGreenOverBlueYellow()
    {
        var tools = new ToolSelectionViewModel([]);
        tools.TilePicker.PaintMode = PaintMode.Wire;
        var toolbar = new PaintOptionsView { DataContext = tools };
        var window = new Window { Content = toolbar, Width = 1700, Height = 160 };
        window.Show();
        try
        {
            Point Position(CheckBox box) => box.TranslatePoint(default, window)!.Value;
            CheckBox[] Boxes(string label) => toolbar.GetVisualDescendants().OfType<CheckBox>()
                .Where(box => box.IsEffectivelyVisible && Equals(box.Content, label))
                .OrderBy(box => Position(box).X).ToArray();

            var red = Boxes(Language.tool_paint_wire_red);
            var green = Boxes(Language.tool_paint_wire_green);
            var blue = Boxes(Language.tool_paint_wire_blue);
            var yellow = Boxes(Language.tool_paint_wire_yellow);
            red.Length.ShouldBe(2);
            for (int i = 0; i < 2; i++)
            {
                Position(green[i]).Y.ShouldBe(Position(red[i]).Y);
                Position(green[i]).X.ShouldBeGreaterThan(Position(red[i]).X);
                Position(blue[i]).Y.ShouldBeGreaterThan(Position(red[i]).Y);
                Position(blue[i]).X.ShouldBe(Position(red[i]).X);
                Position(yellow[i]).Y.ShouldBe(Position(blue[i]).Y);
                Position(yellow[i]).X.ShouldBe(Position(green[i]).X);
            }
            green[0].IsChecked = true;
            blue[0].IsChecked = false;
            tools.TilePicker.GreenWireActive.ShouldBeTrue();
            tools.TilePicker.BlueWireActive.ShouldBeFalse();
            green[1].IsChecked = true;
            blue[1].IsChecked = false;
            var mode = green[1].Parent.ShouldBeOfType<StackPanel>().Children.OfType<ToolOptions>().Single();
            mode.IsEnabled.ShouldBeTrue();
            mode.SelectedItem = WireReplaceMode.Yellow;
            tools.TilePicker.WireReplaceBlue.ShouldBeFalse();
            await Assert.That(tools.TilePicker.WireReplaceModeGreen).IsEqualTo(WireReplaceMode.Yellow);
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task TransparentMaterialsKeepAnOutlineWithoutShrinkingOpaquePreviews()
    {
        foreach (var (kind, id) in new[] { (MaterialKind.Tile, -1), (MaterialKind.Wall, 0),
                     (MaterialKind.Paint, 0), (MaterialKind.Tile, 1) })
        {
            var choice = MaterialChoice.Catalog(kind).Single(item => item.Id == id);
            var row = MaterialPicker.Row(choice, kind).ShouldBeOfType<DockPanel>();
            var swatch = row.Children.OfType<Border>().ShouldHaveSingleItem();
            await Assert.That(swatch.BorderBrush).IsNotNull();
            await Assert.That(swatch.BorderThickness).IsEqualTo(new Thickness(id == 1 ? 0 : 1));
        }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task SelectedButtonsUpdatePreviewWithoutChangingTheModelDuringFiltering()
    {
        var tile = new MaterialPicker { Kind = MaterialKind.Tile, SelectedId = 1 };
        var wall = new MaterialPicker { Kind = MaterialKind.WallMask, SelectedId = 1 };
        var window = new Window { Width = 225, Content = new StackPanel { Children = { tile, wall } } };
        window.Show();
        try
        {
            TilePreview Preview(MaterialPicker picker) => picker.GetVisualDescendants().OfType<TilePreview>().ShouldHaveSingleItem();
            await Assert.That(Preview(tile).Kind).IsEqualTo("Tile");
            await Assert.That(Preview(wall).Kind).IsEqualTo("Wall");
            tile.SelectedId = 2;
            window.UpdateLayout();
            await Assert.That(Preview(tile).Id).IsEqualTo(2);
            var flyout = tile.Flyout.ShouldBeOfType<Flyout>();
            var search = flyout.Content.ShouldBeOfType<DockPanel>().Children.OfType<TextBox>().ShouldHaveSingleItem();
            await Assert.That(search.PlaceholderText).IsEqualTo(Language.picker_search_tiles_placeholder);
            search.InnerLeftContent.ShouldBeOfType<PathIcon>();
            search.InnerRightContent.ShouldBeOfType<Button>();
            search.Text = "1";
            await Assert.That(tile.SelectedId).IsEqualTo(2);
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task NarrowPaletteKeepsSearchFieldsAndListsInsideEachTab()
    {
        var palette = new PaletteView { DataContext = new ToolSelectionViewModel([]) };
        var window = new Window { Content = palette, Width = 360, Height = 600 };
        window.Show();
        try
        {
            var tabs = palette.GetLogicalDescendants().OfType<TabControl>().ShouldHaveSingleItem();
            for (int i = 0; i < 2; i++)
            {
                tabs.SelectedIndex = i;
                window.UpdateLayout();
                var lists = palette.GetVisualDescendants().OfType<TabbedMaterialPicker>().ToArray();
                await Assert.That(lists.Length).IsEqualTo(2);
                foreach (var list in lists)
                {
                    var origin = list.TranslatePoint(default, palette)!.Value;
                    await Assert.That(origin.X >= 0 && origin.X + list.Bounds.Width <= palette.Bounds.Width).IsTrue();
                    var field = list.GetVisualDescendants().OfType<TextBox>().ShouldHaveSingleItem();
                    await Assert.That(field.Bounds.Width).IsBetween(110, 180);
                    var expected = list.Kind is MaterialKind.Tile or MaterialKind.TileMask ? "Tile" : "Wall";
                    await Assert.That(list.GetVisualDescendants().OfType<TilePreview>()).Contains(preview => preview.Kind == expected);
                }
            }
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments(MaterialKind.Tile)]
    [Arguments(MaterialKind.TileMask)]
    [Arguments(MaterialKind.Wall)]
    [Arguments(MaterialKind.WallMask)]
    public async Task PickerKeepsMapColorTextureAndIdSeparateInButtonAndPopup(MaterialKind kind)
    {
        var picker = new MaterialPicker { Kind = kind, SelectedId = 1 };
        var window = new Window { Content = picker, Width = 156, Height = 36 };
        window.Show();
        try
        {
            void Check(Control owner, int id)
            {
                var choice = MaterialChoice.Catalog(kind).Single(item => item.Id == id);
                var texture = owner.GetVisualDescendants().OfType<TilePreview>().Single(p => p.Id == id);
                var row = texture.Parent.ShouldBeOfType<DockPanel>();
                var swatch = row.Children.OfType<Border>().ShouldHaveSingleItem();
                var c = choice.Color;
                swatch.Background.ShouldBeOfType<SolidColorBrush>().Color.ShouldBe(Color.FromArgb(c.A, c.R, c.G, c.B));
                swatch.Bounds.Right.ShouldBeLessThanOrEqualTo(texture.Bounds.Left);
                var number = row.Children.OfType<TextBlock>().Single(x => x.Text == $"[{id}]");
                number.Bounds.Left.ShouldBeGreaterThan(texture.Bounds.Right);
                number.Bounds.Right.ShouldBeLessThanOrEqualTo(row.Bounds.Width + 1);
                ToolTip.GetTip(row).ShouldBe($"{choice.Name} [{id}]");
            }

            Check(picker, 1);
            var flyout = picker.Flyout.ShouldBeOfType<Flyout>();
            flyout.ShowAt(picker);
            Dispatcher.UIThread.RunJobs();
            var popup = flyout.Content.ShouldBeOfType<DockPanel>();
            popup.UpdateLayout();
            Check(popup, 1);
            flyout.Hide();
            picker.SelectedId = 2;
            window.Width = 240;
            window.UpdateLayout();
            Check(picker, 2);
            await Assert.That(picker.SelectedId).IsEqualTo(2);
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task MaskModesKeepTheirIconAndLabelWhenResized()
    {
        var picker = new ToolOptions { Options = typeof(MaskMode) };
        var window = new Window { Content = picker, Width = 180, Height = 36 };
        window.Show();
        try
        {
            foreach (var mode in Enum.GetValues<MaskMode>())
            {
                picker.SelectedItem = mode;
                window.UpdateLayout();
                var label = picker.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == ToolOptions.Label(mode));
                var row = label.Parent.ShouldBeOfType<DockPanel>();
                var icon = row.Children[0];
                icon.Bounds.Width.ShouldBe(14);
                ToolTip.GetTip(row).ShouldBe(ToolOptions.Label(mode));
                picker.Width = 54;
                window.UpdateLayout();
                icon.Bounds.Width.ShouldBe(14);
                await Assert.That(label.IsVisible).IsFalse();
                picker.Width = 160;
                window.UpdateLayout();
                await Assert.That(label.IsVisible).IsTrue();
            }
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task BrickStylePickerShowsSixDistinctShapes()
    {
        var picker = new ToolOptions { Options = typeof(BrickStyle) };
        var window = new Window { Content = picker, Width = 156, Height = 36 };
        window.Show();
        try
        {
            var icons = new HashSet<string>();
            foreach (var brick in Enum.GetValues<BrickStyle>())
            {
                picker.SelectedItem = brick;
                window.UpdateLayout();
                var icon = picker.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single(x => x.Width == 14);
                icon.Bounds.Height.ShouldBe(14);
                icon.Data!.Bounds.Height.ShouldBe(brick == BrickStyle.HalfBrick ? 7 : 14);
                icons.Add(string.Join(",", new[] { new Point(7, 2), new Point(7, 12), new Point(2, 5), new Point(12, 5) }
                    .Select(point => icon.Data.FillContains(point))));
            }
            await Assert.That(icons.Count).IsEqualTo(6);
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task PlatformButtonsUseTheSelectedFrame()
    {
        var frame = WorldConfiguration.PlatformProperties.First();
        var picker = new MaterialPicker { Kind = MaterialKind.Platform, SelectedId = frame.Id };
        var window = new Window { Content = picker };
        window.Show();
        try
        {
            var preview = picker.GetVisualDescendants().OfType<TilePreview>().ShouldHaveSingleItem();
            await Assert.That(preview.Id).IsEqualTo((int)TileType.Platform);
            await Assert.That(preview.U).IsEqualTo(frame.UV.X);
            await Assert.That(preview.V).IsEqualTo(frame.UV.Y);
        }
        finally { window.Close(); }
    }
}
