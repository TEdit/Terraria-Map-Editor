using System;
using System.IO;
using System.Threading.Tasks;
using System.Threading;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit.Terraria.TModLoader;
using TEdit5.Services;

namespace TEdit5.ViewModels;

public partial class MainWindowViewModel
{
    internal enum WorldLoadResult { Loaded, Busy, ConfirmationRequired, Failed }

    internal Func<string, string, Task<bool>>? ConfirmLoad { get; set; }
    internal Func<string, string, Task<bool>>? ConfirmScript { get; set; }
    internal Func<bool>? HasUnsavedPanelChanges { get; set; }
    internal Func<Task<bool>>? ConfirmRecordingAsync { get; set; }
    internal bool HasUnsavedUserChanges => SelectedDocument is { IsModified: true } or { Paste: not null }
        || HasUnsavedPanelChanges?.Invoke() == true;

    internal async Task<WorldLoadResult> LoadWorldCoreAsync(string filename, bool unattended, CancellationToken cancellation = default)
    {
        if (!IsIdle) return ReportOpen(WorldLoadResult.Busy);
        ToolSelection.FinishGesture();
        if (unattended && HasUnsavedUserChanges) return ReportOpen(WorldLoadResult.ConfirmationRequired);

        var result = WorldLoadResult.Failed;
        bool declined = false;
        async Task<bool> Confirm(string title, string message)
        {
            if (!unattended && ConfirmLoad != null)
            {
                if (await ConfirmLoad(title, message)) return true;
                declined = true;
            }
            result = WorldLoadResult.ConfirmationRequired;
            return false;
        }

        try
        {
            await RunAsync(async progress =>
            {
                cancellation.ThrowIfCancellationRequested();
                var check = await World.ValidateWorldFileAsync(filename, progress);
                cancellation.ThrowIfCancellationRequested();
                if (check.IsPreeminent)
                {
                    if (!await Confirm(Language.dialog_newer_version_title,
                        string.Format(Language.dialog_newer_version_prompt, check.Version, WorldConfiguration.CompatibleVersion))) return;
                }
                else if (check.IsCorrupt) throw new InvalidDataException(Language.dialog_world_corrupt_empty);
                else if (!check.IsValid) throw new InvalidDataException(check.Message);

                if (check.IsLegacy && !unattended)
                {
                    string title = check.IsTModLoader ? Language.dialog_legacy_tmodloader_title : Language.dialog_legacy_world_title;
                    string prompt = check.IsTModLoader ? Language.dialog_legacy_tmodloader_prompt : Language.dialog_legacy_world_prompt;
                    if (!await Confirm(title, string.Format(prompt, check.Version))) return;
                }
                else if (!check.IsLegacy && check.IsTModLoader &&
                    !await Confirm(Language.dialog_mod_world_title, Language.dialog_mod_world_prompt)) return;

                cancellation.ThrowIfCancellationRequested();
                if (check.IsPreeminent) WorldConfiguration.ApplyForWorldVersion(check.Version, out _);
                World world;
                try { world = await DocumentService.OpenAsync(filename, progress); }
                catch (RecoverableWorldException error)
                {
                    if (!await Confirm(Language.dialog_invalid_world_title, string.Format(Language.dialog_invalid_world_prompt,
                        DisplayVersion, WorldConfiguration.CompatibleVersion, check.Version,
                        error.InnerException?.Message ?? error.Message))) return;
                    world = error.World;
                }
                if (unattended && HasUnsavedUserChanges)
                {
                    result = WorldLoadResult.ConfirmationRequired;
                    return;
                }
                cancellation.ThrowIfCancellationRequested();
                InstallWorld(world, filename);
                result = WorldLoadResult.Loaded;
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
        return ReportOpen(result, declined);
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
        var canonical = Services.DocumentService.CanonicalPath(path);
        var folder = Path.GetDirectoryName(Path.GetFullPath(path));
        bool backup = !string.Equals(path, canonical, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(folder, Services.DocumentService.AutosaveDirectory, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(folder, Services.DocumentService.BackupDirectory, StringComparison.OrdinalIgnoreCase);
        var next = new DocumentViewModel(world, ToolSelection, ToolSelection.TilePicker)
        {
            FilePath = canonical,
            OriginalBackupPath = backup ? path : null
        };
        ReplaceDocument(next);
        if (!backup) Preferences.RememberWorld(canonical);
    }
}
