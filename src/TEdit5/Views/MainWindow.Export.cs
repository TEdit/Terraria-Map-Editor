using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using TEdit.Common;
using TEdit.Export;
using TEdit.Geometry;
using TEdit.Properties;
using TEdit5.Services;

namespace TEdit5.Views;

public partial class MainWindow
{
    private CancellationTokenSource? _exportCancel;

    private void CancelExportClicked(object? sender, RoutedEventArgs e) => _exportCancel?.Cancel();

    internal Task RequestExportAsync(int scale) => RunAsync(() => ExportAsync(scale));

    private async Task ExportAsync(int scale)
    {
        if (!Model.IsIdle || _current is not { Paste: null } doc) return;
        var map = scale == 0;
        var exportMap = doc.ExportMapTilesAction;
        var exportImage = doc.ExportSelection;
        if (map ? exportMap == null : exportImage == null || !doc.Selection.IsActive) return;
        var title = map ? Language.menu_file_export_map_tiles : Language.toolbar_export;
        using var operation = doc.TryBeginOperation(title);
        if (operation == null) return;
        var area = doc.Selection.IsActive ? doc.Selection.SelectionArea :
            new RectangleInt32(0, 0, doc.World.TilesWide, doc.World.TilesHigh);
        if (area.Width <= 0 || area.Height <= 0) return;

        string? path;
        if (map)
        {
            int levels = LeafletTileExporter.PixelMapZoomLevels.Length + LeafletTileExporter.TexturedZoomLevels.Length;
            if (!await DialogService.ConfirmAsync(this, Language.export_tiles_warning_title,
                string.Format(Language.export_tiles_warning, LeafletTileExporter.CountTotalTiles(area), levels))) return;
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = Language.dialog_select_output_folder
            });
            path = folders.FirstOrDefault()?.TryGetLocalPath();
        }
        else
        {
            long w = (long)area.Width * scale, h = (long)area.Height * scale;
            long mp = w * h / 1_000_000;
            if (mp > 100)
            {
                string estimate = $"{FilePathUtility.FormatFileSize(w * h)}–{FilePathUtility.FormatFileSize(w * h * 2)}";
                if (!await DialogService.ConfirmAsync(this, Language.export_size_warning_title,
                    string.Format(Language.export_size_warning, w, h, mp, estimate))) return;
            }
            var name = string.Join("-", doc.World.Title.Split(Path.GetInvalidFileNameChars()));
            var suggested = $"{name}_{area.Width}x{area.Height}_{scale}x.png";
            FilePickerFileType[] choices =
            [
                new FilePickerFileType(Language.ResourceManager.GetString("export_png_filter", Language.Culture)!)
                    { Patterns = ["*.png"] }
            ];

            var (handled, saved, displayName) = await PlatformHost.Current.TrySaveGeneratedFileAsync(
                this, title, "png", suggested, choices, async localPath =>
                {
                    using var cancel = new CancellationTokenSource();
                    _exportCancel = cancel;
                    doc.ExportCancellation = cancel.Token;
                    CancelExport.IsVisible = true;
                    try
                    {
                        await Model.RunAsync(progress => exportImage!(localPath, scale, progress));
                    }
                    finally
                    {
                        CancelExport.IsVisible = false;
                        doc.ExportCancellation = default;
                        _exportCancel = null;
                    }
                });
            if (handled)
            {
                if (saved)
                    await DialogService.MessageAsync(this, title, string.Format(Language.export_complete, displayName ?? suggested));
                return;
            }

            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = title, DefaultExtension = "png",
                SuggestedFileName = suggested,
                FileTypeChoices = choices
            });
            path = file?.TryGetLocalPath();
        }
        if (string.IsNullOrEmpty(path) || doc != _current) return;

        using var cancel = new CancellationTokenSource();
        _exportCancel = cancel;
        doc.ExportCancellation = cancel.Token;
        CancelExport.IsVisible = true;
        bool success = true;
        try
        {
            await Model.RunAsync(async progress =>
            {
                if (map) success = await exportMap!(path, area, progress);
                else await exportImage!(path, scale, progress);
            });
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { return; }
        finally
        {
            CancelExport.IsVisible = false;
            doc.ExportCancellation = default;
            _exportCancel = null;
        }
        if (success && !cancel.IsCancellationRequested)
            await DialogService.MessageAsync(this, title, map ? string.Format(Language.export_tiles_complete, path)
                : string.Format(Language.export_complete, Path.GetFileName(path)));
    }
}
