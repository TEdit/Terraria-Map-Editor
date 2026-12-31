using System.Linq;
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
    }

    private void ApplyShapeClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ToolSelectionViewModel { Document: { } doc } tools) tools.Drawing.Apply(doc);
    }

    private void CancelShapeClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ToolSelectionViewModel tools) tools.Drawing.Cancel();
    }

    private void EditSelection(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ToolSelectionViewModel { Document: { Operation: null, Paste: null } doc } vm &&
            sender is Button { Tag: string tag } &&
            System.Enum.TryParse<TEdit.Editor.Interaction.SelectionAction>(tag, out var action))
            vm.Settings.Selection.Apply(doc.Session, action);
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
