using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using TEdit.Editor;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit5.ViewModels.WorldPanels;

namespace TEdit5.Views.WorldPanels;

public partial class ExpandWorldDialog : Window
{
    public ExpandWorldDialog() => InitializeComponent();

    private void Cancel(object? sender, RoutedEventArgs e) => Close(false);
    private void Accept(object? sender, RoutedEventArgs e) => Close(true);

    public static async Task<World?> ShowAsync(Window owner, DocumentViewModel doc)
    {
        using var operation = doc.TryBeginOperation(Language.progress_cloning_world);
        if (operation == null || doc.Paste != null || !await CanResizeAsync(owner, doc.World)) return null;
        var model = new ExpandWorldViewModel(doc.World.TilesWide, doc.World.TilesHigh);
        var dialog = new ExpandWorldDialog { DataContext = model };
        if (!await dialog.ShowDialog<bool>(owner)) return null;
        if (model.NewWidth == model.MinimumWidth && model.NewHeight == model.MinimumHeight) return null;
        return await TransformAsync(owner, () => WorldTransform.Expand(doc.World, model.NewWidth, model.NewHeight));
    }

    public static async Task<World?> CropAsync(Window owner, DocumentViewModel doc)
    {
        if (!doc.Selection.IsActive || doc.Paste != null) return null;
        using var operation = doc.TryBeginOperation(Language.progress_cloning_world);
        if (operation == null || !await CanResizeAsync(owner, doc.World)) return null;
        var area = doc.Selection.SelectionArea;
        if (!await DialogService.ConfirmAsync(owner, Language.dialog_crop_world_title, Language.dialog_crop_world_prompt))
            return null;
        var borders = await DialogService.ShowAsync(owner, Language.dialog_crop_world_borders_title,
            Language.dialog_crop_world_borders_prompt, Language.common_yes, Language.common_no);
        if (borders < 0) return null;
        return await TransformAsync(owner, () => WorldTransform.Crop(doc.World, area, borders == 0));
    }

    private static async Task<bool> CanResizeAsync(Window owner, World world)
    {
        if (WorldTransform.CanResize(world)) return true;
        await DialogService.MessageAsync(owner, Language.common_error,
            Language.ResourceManager.GetString("dialog_resize_format_unsupported", Language.Culture)!);
        return false;
    }

    private static async Task<World?> TransformAsync(Window owner, Func<World> transform)
    {
        try
        {
            return await Task.Run(transform);
        }
        catch (Exception ex)
        {
            await DialogService.MessageAsync(owner, Language.common_error, ex.Message);
            return null;
        }
    }
}
