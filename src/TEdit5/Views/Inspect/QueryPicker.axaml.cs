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
        SelectAll.MaxWidth = DeselectAll.MaxWidth = System.Math.Max(1, (args.NewSize.Width - 8) / 2);
        Grid.SetColumnSpan(SearchBox, narrow ? 3 : 1);
        Grid.SetRow(SelectAll, narrow ? 1 : 0);
        Grid.SetRow(DeselectAll, narrow ? 1 : 0);
        ((Grid)sender!).RowSpacing = narrow ? 4 : 0;
    }

    private void SelectVisible(object? sender, RoutedEventArgs e) => SetVisible(true);
    private void DeselectVisible(object? sender, RoutedEventArgs e) => SetVisible(false);

    private void SetVisible(bool value)
    {
        if (DataContext is QueryPickerViewModel picker)
            foreach (var row in picker.Rows) row.IsChecked = value;
    }
}
