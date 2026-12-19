using System;
using System.ComponentModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using TEdit.Terraria;

namespace TEdit.Editor.Session;

public enum WorldLoadResult { Loaded, Busy, ConfirmationRequired, Failed }
public sealed record WorldLoad(WorldLoadResult Result, World? World = null, bool Declined = false);

public sealed partial class SessionFiles
{
    /// <summary>Validate and read a candidate. The host installs it only after every check succeeds.</summary>
    public async Task<WorldLoad> LoadAsync(string filename, bool unattended,
        IProgress<ProgressChangedEventArgs>? progress = null, CancellationToken cancellation = default,
        Func<bool>? hasUnsavedChanges = null, Func<string, string, Task<bool>>? confirm = null,
        string displayVersion = "")
    {
        if (unattended && hasUnsavedChanges?.Invoke() == true) return new(WorldLoadResult.ConfirmationRequired);
        bool declined = false;
        WorldLoad NeedsConfirmation() => new(WorldLoadResult.ConfirmationRequired, Declined: declined);

        async Task<bool> Confirm(string title, string message)
        {
            if (unattended || confirm == null) return false;
            declined = !await confirm(title, message);
            return !declined;
        }

        try
        {
            cancellation.ThrowIfCancellationRequested();
            var check = await World.ValidateWorldFileAsync(filename, progress);
            cancellation.ThrowIfCancellationRequested();
            if (check.IsPreeminent)
            {
                if (!await Confirm(EditorText.Get("dialog_newer_version_title"),
                    string.Format(EditorText.Get("dialog_newer_version_prompt"), check.Version, WorldConfiguration.CompatibleVersion)))
                    return NeedsConfirmation();
            }
            else if (check.IsCorrupt) throw new InvalidDataException(EditorText.Get("dialog_world_corrupt_empty"));
            else if (!check.IsValid) throw new InvalidDataException(check.Message);

            if (check.IsLegacy && !unattended)
            {
                string title = EditorText.Get(check.IsTModLoader ? "dialog_legacy_tmodloader_title" : "dialog_legacy_world_title");
                string prompt = EditorText.Get(check.IsTModLoader ? "dialog_legacy_tmodloader_prompt" : "dialog_legacy_world_prompt");
                if (!await Confirm(title, string.Format(prompt, check.Version)))
                    return NeedsConfirmation();
            }
            else if (!check.IsLegacy && check.IsTModLoader &&
                !await Confirm(EditorText.Get("dialog_mod_world_title"), EditorText.Get("dialog_mod_world_prompt")))
                return NeedsConfirmation();

            cancellation.ThrowIfCancellationRequested();
            if (check.IsPreeminent) WorldConfiguration.ApplyForWorldVersion(check.Version, out _);
            World world;
            try { world = await OpenAsync(filename, progress); }
            catch (RecoverableWorldException error)
            {
                if (!await Confirm(EditorText.Get("dialog_invalid_world_title"), string.Format(EditorText.Get("dialog_invalid_world_prompt"),
                    displayVersion, WorldConfiguration.CompatibleVersion, check.Version,
                    error.InnerException?.Message ?? error.Message)))
                    return NeedsConfirmation();
                world = error.World;
            }
            if (unattended && hasUnsavedChanges?.Invoke() == true) return new(WorldLoadResult.ConfirmationRequired);
            cancellation.ThrowIfCancellationRequested();
            return new(WorldLoadResult.Loaded, world);
        }
        catch (Exception error) when (unattended && error is not OperationCanceledException)
        {
            log?.Invoke("world.open.failed", error);
            return new(WorldLoadResult.Failed);
        }
    }
}
