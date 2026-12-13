using System;
using System.Linq;
using Avalonia.VisualTree;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Data.Converters;
using TEdit.Editor;
using TEdit.Properties;
using TEdit5.Services;
using TEdit5.ViewModels;

namespace TEdit5.Views.Tools;

public partial class PaletteView : UserControl
{
    public static readonly MaskPreset[] Presets = [MaskPreset.Off, MaskPreset.ExactMatch, MaskPreset.Custom];
    public static readonly FuncValueConverter<MaskPreset, string> PresetLabel = new(preset => ToolOptions.Label(preset));

    public PaletteView() => InitializeComponent();

    private void FitLists(object? sender, SizeChangedEventArgs e)
    {
        if (sender is not ScrollViewer { Content: StackPanel content }) return;
        // Keep the two pickers aligned and allocate spare height to their virtualized lists.
        var pickers = content.GetVisualDescendants().OfType<TabbedMaterialPicker>().ToArray();
        if (pickers.Length == 0) return;
        double otherControls = content.DesiredSize.Height - pickers[0].ListHeight;
        double height = Math.Max(130, Math.Floor(e.NewSize.Height - otherControls));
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
