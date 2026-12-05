using System.Linq;
using System.Windows;
using System.Windows.Controls;
using TEdit.Terraria.Objects;
using TEdit.ViewModel;

namespace TEdit.View;

/// <summary>
/// Interaction logic for MorphBiomeView.xaml
/// </summary>
public partial class MorphBiomeView : UserControl
{
    public MorphBiomeView()
    {
        InitializeComponent();
    }

    private void ExcludeTile_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not WorldViewModel vm ||
            TileToExclude.SelectedItem is not TileProperty { Id: >= 0 and <= ushort.MaxValue } tile)
            return;

        var excludedTiles = vm.MorphToolOptions.ExcludedTiles;
        if (!excludedTiles.Any(excluded => excluded.Id == tile.Id))
            excludedTiles.Add(tile);

        TileToExclude.SelectedItem = null;
    }

    private void RemoveTileExclusion_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is WorldViewModel vm && ExcludedTiles.SelectedItem is TileProperty tile)
            vm.MorphToolOptions.ExcludedTiles.Remove(tile);
    }
}
