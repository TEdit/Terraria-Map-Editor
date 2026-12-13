using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Interactivity;
using Avalonia.Media;
using TEdit.Common;
using TEdit5.ViewModels.Inspect;

namespace TEdit5.Views.Inspect;

public partial class QueryPicker : UserControl
{
    public static readonly FuncValueConverter<TEditColor?, IBrush?> Swatch = new(value =>
        value is { } c ? new SolidColorBrush(Color.FromArgb(c.A, c.R, c.G, c.B)) : null);

    public QueryPicker() => InitializeComponent();

    private void FitSearch(object? sender, SizeChangedEventArgs args)
    {
        bool narrow = args.NewSize.Width < SelectAll.DesiredSize.Width + DeselectAll.DesiredSize.Width + 100;
        SelectAll.MaxWidth = DeselectAll.MaxWidth = System.Math.Max(1, (args.NewSize.Width - 4) / 2);
        var grid = (Grid)sender!;
        grid.ColumnSpacing = narrow ? 0 : 4;
        SelectAll.Margin = narrow ? new Thickness(0, 0, 2, 0) : default;
        DeselectAll.Margin = narrow ? new Thickness(2, 0, 0, 0) : default;
        grid.ColumnDefinitions[1].Width = narrow ? GridLength.Star : GridLength.Auto;
        grid.ColumnDefinitions[2].Width = narrow ? new GridLength(0) : GridLength.Auto;
        Grid.SetColumnSpan(SearchBox, narrow ? 2 : 1);
        Grid.SetColumn(SelectAll, narrow ? 0 : 1);
        Grid.SetColumn(DeselectAll, narrow ? 1 : 2);
        SelectAll.HorizontalAlignment = DeselectAll.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
        Grid.SetRow(SelectAll, narrow ? 1 : 0);
        Grid.SetRow(DeselectAll, narrow ? 1 : 0);
        grid.RowSpacing = narrow ? 4 : 0;
    }

    private void SelectVisible(object? sender, RoutedEventArgs e) => SetVisible(true);
    private void DeselectVisible(object? sender, RoutedEventArgs e) => SetVisible(false);

    private void SetVisible(bool value)
    {
        if (DataContext is QueryPickerViewModel picker)
            foreach (var row in picker.Rows) row.IsChecked = value;
    }
}
