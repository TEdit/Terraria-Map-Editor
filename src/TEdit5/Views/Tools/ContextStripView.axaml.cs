using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit.Terraria.Objects;
using TEdit.Terraria.DataModel;
using TEdit5.ViewModels;

namespace TEdit5.Views.Tools;

public partial class ContextStripView : UserControl
{
    public ContextStripView()
    {
        InitializeComponent();
        SizeChanged += (_, args) =>
        {
            bool compact = args.NewSize.Width < 850;
            DeselectLabel.IsVisible = ExportLabel.IsVisible = !compact;
            foreach (var slider in this.GetVisualDescendants().OfType<Slider>())
                if (slider.Parent is Grid grid && grid.Classes.Contains("brush"))
                    slider.Width = args.NewSize.Width < 500 ? 42 : compact ? 48 : 90;
        };
        StripScroll.ScrollChanged += (_, e) =>
        {
            if (e.ViewportDelta.X != 0 || e.ExtentDelta.X != 0) FitOptionGroups();
        };
        PaintOptions.SizeChanged += (_, _) => FitOptionGroups();
        MorphOptions.SizeChanged += (_, _) => FitOptionGroups();
    }

    // Keep the first page of the toolbar from ending halfway through a picker.
    // Leave the deferred group intact in the same tab order and scroll extent.
    private void FitOptionGroups()
    {
        var groups = MorphOptions.IsVisible ? MorphOptions : PaintOptions.Content as StackPanel;
        if (groups == null || !groups.IsEffectivelyVisible ||
            groups.TranslatePoint(default, StripScroll) is not { } origin) return;
        double x = origin.X + StripScroll.Offset.X;
        double end = StripScroll.Viewport.Width;
        if (end <= 0 || x < 0) return;
        foreach (var group in groups.Children)
        {
            if (!group.IsVisible) continue;
            double width = group.Bounds.Width;
            double gap = x > 0 && x < end && x + width > end && width <= end
                ? System.Math.Ceiling(end - x) : 0;
            group.Margin = new Thickness(gap, 0, 0, 0);
            x += gap + width + groups.Spacing;
        }
    }

    private async void Export(object? sender, RoutedEventArgs args)
    {
        if (sender is MenuItem { Tag: string tag } && int.TryParse(tag, out var scale)
            && TopLevel.GetTopLevel(this) is MainWindow owner)
            await owner.RequestExportAsync(scale);
    }

    public static readonly FuncValueConverter<MorphMode, string> MorphTooltip = new(mode =>
        mode == MorphMode.SafeConvert ? Language.MorphBiome_SafeConversion_Tooltip : Language.MorphBiome_DestructiveConversion_Tooltip);

    public static readonly FuncValueConverter<string, string> BiomeLabel = new(name =>
        Language.ResourceManager.GetString($"MorphBiome_{name}", Language.Culture) ?? name ?? string.Empty);

    private void Exclude(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not ToolSelectionViewModel vm) return;
        var tile = WorldConfiguration.TileProperties.FirstOrDefault(t => t.Id == ExcludedTile.SelectedId);
        if (tile != null && !vm.Morph.ExcludedTiles.Contains(tile))
            vm.Morph.ExcludedTiles.Add(tile);
    }

    private void Remove(object? sender, RoutedEventArgs args)
    {
        if (DataContext is ToolSelectionViewModel vm && ExcludedList.SelectedItem is TileProperty tile)
            vm.Morph.ExcludedTiles.Remove(tile);
    }
}
