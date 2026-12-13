using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit.Terraria.Loaders;
using TEdit5.ViewModels;
using TEdit5.Views;
using TEdit5.Views.Tools;

namespace TEdit5.Tests.Tools;

public class MaterialPickerTests
{
    [Theory]
    [InlineData("de-DE")]
    [InlineData("ar-BH")]
    public void SyntheticMaterialsFollowTheEditorLanguageEvenWithAResidentCatalog(string locale)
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
                Assert.Equal(Language.common_air, choice.Name);
                Assert.True(choice.Matches(Language.common_air));
            }
            foreach (var kind in new[] { MaterialKind.Wall, MaterialKind.WallMask })
                Assert.Equal(Language.wall_sky, MaterialChoice.Catalog(kind).Single(item => item.Id == 0).Name);
            Assert.Equal(Language.common_none, MaterialChoice.Catalog(MaterialKind.Paint).Single(item => item.Id == 0).Name);
            Assert.Equal(original, air.LocalizedName);
        }
        finally { CultureInfo.CurrentUICulture = previous; }
    }

    [Fact]
    public void LocalizedSearchUsesSharedTerrariaNamesWithoutChangingTheHostsCatalog()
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
            Assert.Equal(stone, choice.Name);
            Assert.True(choice.Matches(stone));
            Assert.True(choice.Matches("1"));
            Assert.Equal(names.Walls["Stone"], MaterialChoice.Catalog(MaterialKind.Wall).Single(item => item.Id == 1).Name);
            Assert.Equal(names.Items["RedPaint"], MaterialChoice.Catalog(MaterialKind.Paint).Single(item => item.Id == 1).Name);
            Assert.Same(store, TerrariaDataStore.Instance);
            Assert.Equal(before, (store.CurrentLocale, tile.Name, tile.LocalizedName));
        }
        finally { CultureInfo.CurrentUICulture = previous; }
    }

    [AvaloniaFact]
    public void TransparentMaterialsKeepAnOutlineWithoutShrinkingOpaquePreviews()
    {
        foreach (var (kind, id) in new[] { (MaterialKind.Tile, -1), (MaterialKind.Wall, 0),
                     (MaterialKind.Paint, 0), (MaterialKind.Tile, 1) })
        {
            var choice = MaterialChoice.Catalog(kind).Single(item => item.Id == id);
            var row = Assert.IsType<DockPanel>(MaterialPicker.Row(choice, kind));
            var swatch = Assert.Single(row.Children.OfType<Border>());
            Assert.NotNull(swatch.BorderBrush);
            Assert.Equal(new Thickness(id == 1 ? 0 : 1), swatch.BorderThickness);
        }
    }

    [AvaloniaFact]
    public void SelectedButtonsUpdatePreviewWithoutChangingTheModelDuringFiltering()
    {
        var tile = new MaterialPicker { Kind = MaterialKind.Tile, SelectedId = 1 };
        var wall = new MaterialPicker { Kind = MaterialKind.WallMask, SelectedId = 1 };
        var window = new Window { Width = 225, Content = new StackPanel { Children = { tile, wall } } };
        window.Show();
        try
        {
            TilePreview Preview(MaterialPicker picker) => Assert.Single(picker.GetVisualDescendants().OfType<TilePreview>());
            Assert.Equal("Tile", Preview(tile).Kind);
            Assert.Equal("Wall", Preview(wall).Kind);
            tile.SelectedId = 2;
            window.UpdateLayout();
            Assert.Equal(2, Preview(tile).Id);
            var flyout = Assert.IsType<Flyout>(tile.Flyout);
            var search = Assert.Single(Assert.IsType<DockPanel>(flyout.Content).Children.OfType<TextBox>());
            Assert.Equal(Language.picker_search_tiles_placeholder, search.PlaceholderText);
            Assert.IsType<PathIcon>(search.InnerLeftContent);
            Assert.IsType<Button>(search.InnerRightContent);
            search.Text = "1";
            Assert.Equal(2, tile.SelectedId);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void NarrowPaletteKeepsSearchFieldsAndListsInsideEachTab()
    {
        var palette = new PaletteView { DataContext = new ToolSelectionViewModel([]) };
        var window = new Window { Content = palette, Width = 360, Height = 600 };
        window.Show();
        try
        {
            var tabs = Assert.Single(palette.GetLogicalDescendants().OfType<TabControl>());
            for (int i = 0; i < 2; i++)
            {
                tabs.SelectedIndex = i;
                window.UpdateLayout();
                var lists = palette.GetVisualDescendants().OfType<TabbedMaterialPicker>().ToArray();
                Assert.Equal(2, lists.Length);
                foreach (var list in lists)
                {
                    var origin = list.TranslatePoint(default, palette)!.Value;
                    Assert.True(origin.X >= 0 && origin.X + list.Bounds.Width <= palette.Bounds.Width);
                    var field = Assert.Single(list.GetVisualDescendants().OfType<TextBox>());
                    Assert.InRange(field.Bounds.Width, 110, 180);
                    var expected = list.Kind is MaterialKind.Tile or MaterialKind.TileMask ? "Tile" : "Wall";
                    Assert.Contains(list.GetVisualDescendants().OfType<TilePreview>(), preview => preview.Kind == expected);
                }
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void PlatformButtonsUseTheSelectedFrame()
    {
        var frame = WorldConfiguration.PlatformProperties.First();
        var picker = new MaterialPicker { Kind = MaterialKind.Platform, SelectedId = frame.Id };
        var window = new Window { Content = picker };
        window.Show();
        try
        {
            var preview = Assert.Single(picker.GetVisualDescendants().OfType<TilePreview>());
            Assert.Equal((int)TileType.Platform, preview.Id);
            Assert.Equal(frame.UV.X, preview.U);
            Assert.Equal(frame.UV.Y, preview.V);
        }
        finally { window.Close(); }
    }
}
