using System;
using System.Linq;
using Avalonia.VisualTree;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using TEdit.Editor;
using TEdit.Properties;
using TEdit5.Services;
using TEdit5.ViewModels;

namespace TEdit5.Views.Tools;

public partial class PaletteView : UserControl
{
    public static readonly MaskPreset[] Presets = [MaskPreset.Off, MaskPreset.ExactMatch, MaskPreset.Custom];

    public PaletteView()
    {
        InitializeComponent();
        SizeChanged += (_, e) =>
        {
            // Preserve a full mask result row at the minimum editor height.
            bool compact = e.NewSize.Height < 300;
            Heading.Margin = new Thickness(2, 0, 0, compact ? 0 : 4);
            ReplaceActions.Margin = new Thickness(0, compact ? 2 : 6);
            MaskActions.Margin = compact ? new Thickness(0, 2, 4, 2) : new Thickness(0, 3, 4, 6);
        };
    }

    private void FitLists(object? sender, SizeChangedEventArgs e)
    {
        if (sender is not ScrollViewer { Content: StackPanel content } pane) return;
        // A clipped inner list can reach its own end while its last rows are still
        // outside the outer viewport. Give both pickers the space actually visible.
        var pickers = content.GetVisualDescendants().OfType<TabbedMaterialPicker>().ToArray();
        if (pickers.Length == 0) return;
        double otherControls = content.DesiredSize.Height - pickers[0].ListHeight;
        double minimum = Math.Clamp(Math.Floor(e.NewSize.Height * 0.65), 64, 130);
        double available = Math.Max(28, Math.Floor(e.NewSize.Height - pickers[0].ListTop(pane) - 4));
        double height = Math.Min(available, Math.Max(minimum, Math.Floor(e.NewSize.Height - otherControls)));
        foreach (var picker in pickers) picker.ListHeight = height;
    }

    private async void ReplaceAll(object? sender, RoutedEventArgs e) => await ReplaceAsync(false);
    private async void ReplaceSelection(object? sender, RoutedEventArgs e) => await ReplaceAsync(true);

    private async Task ReplaceAsync(bool selectionOnly)
    {
        if (DataContext is not ToolSelectionViewModel vm || vm.Document == null) return;
        if (vm.MaskSettings.AllMasksOff)
        {
            await DialogService.MessageAsync(this, Language.dialog_replace_title, Language.dialog_replace_mask_warning);
            return;
        }

        try
        {
            await vm.ReplaceAsync(selectionOnly);
        }
        catch (Exception ex)
        {
            await DialogService.MessageAsync(this, Language.common_error, ex.Message);
        }
    }
}
