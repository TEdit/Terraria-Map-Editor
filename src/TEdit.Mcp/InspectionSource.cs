using TEdit.Editor.Session;
using System;
using System.Threading;
using System.Threading.Tasks;
using TEdit.Scripting.Execution;
using TEdit.Terraria;

namespace TEdit.Mcp;

internal sealed class InspectionSource(IMcpEditorHost editor)
{
    internal Task<InspectionResult> Read(Func<World, IMcpEditorHost, object> capture, CancellationToken token) =>
        OnUiAsync(() =>
        {
            var rejection = editor.TryAcquire(false, null, out var lease, "MCP inspection");
            if (rejection == OperationRejection.NoWorld) return new InspectionResult("no_world", new { action = "open_world_in_tedit" });
            if (lease == null) return InspectionResult.Error("busy");
            using (lease)
            using (lease.Enter())
            {
                var revision = editor.Revision!.Value;
                var snapshot = capture(editor.CurrentWorld, editor);
                if (snapshot is InspectionResult result) return result;
                return InspectionResult.Ok(new { revision.WorldId, worldRevision = revision.Revision, snapshot });
            }
        }, token);

    internal Task<InspectionResult> Status(Guid instance, McpPreferences settings, CancellationToken token) => OnUiAsync(() =>
        InspectionResult.Ok(new { instanceId = instance, nextRequestId = Guid.CreateVersion7(),
            connectionMode = "client_profile", scriptExecution = settings.AllowEdits && settings.AllowScripts,
            access = settings.AllowEdits ? "drawing" : "inspect_only", busy = editor.IsBusy,
            world = editor.Revision, pendingPrompts = editor.PendingPrompts() }), token, background: false);

    internal Task<InspectionResult> DismissPrompt(Guid promptId, CancellationToken token) => OnUiAsync(() =>
        editor.DismissPrompt(promptId)
            ? InspectionResult.Ok(new { dismissed = true })
            : InspectionResult.Error("prompt_not_found"), token, background: false);

    private async Task<InspectionResult> OnUiAsync(Func<InspectionResult> read, CancellationToken caller, bool background = true)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(caller);
        deadline.CancelAfter(TimeSpan.FromSeconds(3));
        try { return await editor.InvokeAsync(read, deadline.Token, background); }
        catch (OperationCanceledException) when (!caller.IsCancellationRequested) { return InspectionResult.Error("editor_timeout"); }
    }

    internal async Task<InspectionResult> LoadWorld(string path, CancellationToken token)
    {
        Task<WorldLoadResult>? loading = null;
        var started = await OnUiAsync(() =>
        {
            if (editor.IsBusy) return InspectionResult.Error("busy");
            if (editor.HasUnsavedUserChanges) return InspectionResult.Error("unsaved_changes");
            loading = editor.LoadAsync(path, token);
            return InspectionResult.Ok(new { started = true });
        }, token);
        if (loading == null) return started;
        return (await loading.WaitAsync(token)) switch
        {
            WorldLoadResult.Loaded => InspectionResult.Ok(new { loaded = true }),
            WorldLoadResult.Busy => InspectionResult.Error("busy"),
            WorldLoadResult.ConfirmationRequired => InspectionResult.Error("confirmation_required"),
            _ => InspectionResult.Error("world_load_failed")
        };
    }
}
