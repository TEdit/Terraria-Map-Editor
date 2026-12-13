using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using TEdit.Scripting.Execution;
using TEdit.Terraria;
using TEdit5.Services;
using TEdit5.ViewModels;

namespace TEdit.Mcp;

internal sealed class InspectionSource(McpEditor editor, Dispatcher dispatcher)
{
    internal Task<InspectionResult> Read(Func<World, DocumentViewModel, object> capture, CancellationToken token) =>
        OnUiAsync(() =>
        {
            var operations = editor.WorldOperations;
            var rejection = operations.TryAcquire(false, null, out var lease, "MCP inspection");
            if (rejection == OperationRejection.NoWorld) return new InspectionResult("no_world", new { action = "open_world_in_tedit" });
            if (lease == null) return InspectionResult.Error("busy");
            using (lease)
            using (lease.Enter())
            {
                var revision = operations.Revision!.Value;
                var snapshot = capture(editor.CurrentWorld, operations.Document!);
                if (snapshot is InspectionResult result) return result;
                return InspectionResult.Ok(new { revision.WorldId, worldRevision = revision.Revision, snapshot });
            }
        }, token);

    internal Task<InspectionResult> Status(Guid instance, McpPreferences settings, CancellationToken token) => OnUiAsync(() =>
        InspectionResult.Ok(new { instanceId = instance, nextRequestId = Guid.CreateVersion7(),
            connectionMode = "client_profile", scriptExecution = settings.AllowEdits && settings.AllowScripts,
            access = settings.AllowEdits ? "drawing" : "inspect_only", busy = editor.WorldOperations.IsBusy,
            world = editor.WorldOperations.Revision, pendingPrompts = DialogService.PendingEditorPrompts() }), token, DispatcherPriority.Normal);

    internal Task<InspectionResult> DismissPrompt(Guid promptId, CancellationToken token) => OnUiAsync(() =>
        DialogService.DismissEditorPrompt(promptId)
            ? InspectionResult.Ok(new { dismissed = true })
            : InspectionResult.Error("prompt_not_found"), token, DispatcherPriority.Normal);

    private async Task<InspectionResult> OnUiAsync(Func<InspectionResult> read, CancellationToken caller, DispatcherPriority? priority = null)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(caller);
        deadline.CancelAfter(TimeSpan.FromSeconds(3));
        try { return await dispatcher.InvokeAsync(read, priority ?? DispatcherPriority.Background, deadline.Token); }
        catch (OperationCanceledException) when (!caller.IsCancellationRequested) { return InspectionResult.Error("editor_timeout"); }
    }

    internal async Task<InspectionResult> LoadWorld(string path, CancellationToken token)
    {
        Task<MainWindowViewModel.WorldLoadResult>? loading = null;
        var started = await OnUiAsync(() =>
        {
            if (editor.WorldOperations.IsBusy) return InspectionResult.Error("busy");
            if (editor.Model.HasUnsavedUserChanges) return InspectionResult.Error("unsaved_changes");
            loading = editor.Model.LoadWorldCoreAsync(path, unattended: true, cancellation: token);
            return InspectionResult.Ok(new { started = true });
        }, token);
        if (loading == null) return started;
        return (await loading.WaitAsync(token)) switch
        {
            MainWindowViewModel.WorldLoadResult.Loaded => InspectionResult.Ok(new { loaded = true }),
            MainWindowViewModel.WorldLoadResult.Busy => InspectionResult.Error("busy"),
            MainWindowViewModel.WorldLoadResult.ConfirmationRequired => InspectionResult.Error("confirmation_required"),
            _ => InspectionResult.Error("world_load_failed")
        };
    }
}
