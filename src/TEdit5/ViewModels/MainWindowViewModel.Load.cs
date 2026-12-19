using System;
using System.Threading.Tasks;
using System.Threading;
using TEdit.Properties;
using TEdit.Editor.Session;
using TEdit.Terraria;
using TEdit.Terraria.TModLoader;
using TEdit5.Services;

namespace TEdit5.ViewModels;

public partial class MainWindowViewModel
{
    internal Func<string, string, Task<bool>>? ConfirmLoad { get; set; }
    internal Func<string, string, Task<bool>>? ConfirmScript { get; set; }
    internal Func<bool>? HasUnsavedPanelChanges { get; set; }
    internal Func<Task<bool>>? ConfirmRecordingAsync { get; set; }
    internal bool HasUnsavedUserChanges => SelectedDocument is { IsModified: true } or { Paste: not null }
        || HasUnsavedPanelChanges?.Invoke() == true;

    internal async Task<WorldLoadResult> LoadWorldCoreAsync(string filename, bool unattended, CancellationToken cancellation = default,
        bool allowReentry = false)
    {
        if (_busy) return ReportOpen(WorldLoadResult.Busy);
        using var operation = EditorOperation.TryStart(ToolSelection.Operations, Language.menu_file_open,
            allowReentry: allowReentry, allowNoWorld: true);
        if (operation == null) return ReportOpen(WorldLoadResult.Busy);
        ToolSelection.FinishGesture();

        WorldLoad outcome = new(WorldLoadResult.Failed);
        try
        {
            await RunAsync(async progress =>
            {
                outcome = await DocumentService.Files.LoadAsync(filename, unattended, progress, cancellation,
                    () => HasUnsavedUserChanges, ConfirmLoad, DisplayVersion);
                if (outcome.World is { } world)
                {
                    cancellation.ThrowIfCancellationRequested();
                    InstallWorld(world, filename);
                }
            });
        }
        catch (OperationCanceledException)
        {
            DesktopDiagnostics.Info("world.open", "status=cancelled");
            throw;
        }
        catch (Exception error)
        {
            DesktopDiagnostics.Warn("world.open.failed", error);
            if (!unattended) throw;
            return WorldLoadResult.Failed;
        }
        // The shared loader already logged a failed unattended read.
        return outcome.Result == WorldLoadResult.Failed ? outcome.Result : ReportOpen(outcome.Result, outcome.Declined);
    }

    private WorldLoadResult ReportOpen(WorldLoadResult result, bool declined = false)
    {
        DesktopDiagnostics.Info("world.open", result switch
        {
            WorldLoadResult.Loaded when SelectedDocument?.World.IsTModLoader == true => "status=ok kind=tmod",
            WorldLoadResult.Loaded => "status=ok kind=vanilla",
            WorldLoadResult.Busy => "status=busy",
            WorldLoadResult.ConfirmationRequired when declined => "status=declined",
            WorldLoadResult.ConfirmationRequired => "status=confirmation-required",
            _ => "status=failed"
        });
        return result;
    }

    private void InstallWorld(World world, string path)
    {
        if (world.TwldData != null) TwldFile.RegisterModProperties(world.TwldData);
        var (canonical, backup) = DocumentService.Files.Identify(path);
        var next = new DocumentViewModel(world, ToolSelection, ToolSelection.TilePicker)
        {
            FilePath = canonical,
            OriginalBackupPath = backup
        };
        ReplaceDocument(next);
        if (backup == null) Preferences.RememberWorld(canonical);
    }
}
