using System;
using System.ComponentModel;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
#if TEDIT_AVALONIA
using Avalonia.Threading;
using WorldViewModel = TEdit.Mcp.McpEditor;
#else
using System.Windows.Threading;
#endif
using Microsoft.AspNetCore.Http;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using TEdit.Scripting.Execution;
using TEdit.ViewModel;

namespace TEdit.Mcp;

internal sealed class WorldCommandHost(WorldViewModel vm, Dispatcher dispatcher)
{
    public async Task<EditOutcome?> Run(string command, WorldRevision expected, CancellationToken token)
    {
        try { return await await dispatcher.InvokeAsync(() => RunOnUi(command, expected), DispatcherPriority.Normal, token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return new("canceled", null, 0); }
    }

    // Once started, a save or history step always finishes. Stopping halfway would leave neither state.
    private async Task<EditOutcome?> RunOnUi(string command, WorldRevision expected)
    {
        var rejection = vm.WorldOperations.TryAcquire(true, expected, out var lease, "MCP " + command);
        if (lease == null) return new("failed", rejection switch
        {
            OperationRejection.NoWorld => "no_world", OperationRejection.StaleWorld => "stale_world", _ => "busy"
        }, 0);
        using (lease)
        using (lease.Enter())
        {
            try
            {
                if (command == "save")
                    return await vm.SaveUnattendedAsync() is string error ? new("failed", error, 0) : new("succeeded", null, 0);

                int offset = command == "undo" ? -1 : 1;
                var undo = vm.UndoManager;
                int target = undo.CurrentIndex + offset;
                if (target < 0 || target > undo.History.Count) return new("failed", "nothing_to_" + command, 0);
                int changed = await vm.ReplayHistoryAsync(target);
                return undo.CurrentIndex == target ? new("succeeded", null, changed) : new("failed", "history_unavailable", changed);
            }
            catch { return new("failed", command + "_failed", 0); }
        }
    }
}

[McpServerToolType]
internal sealed class WorldTools(McpServerService server, WorldCommandHost host, IHttpContextAccessor http)
{
    [McpServerTool(Name = "save_world", UseStructuredContent = true, OutputSchemaType = typeof(InspectionResult))]
    [Description("Save the open world to its own file, as the editor's Save command does. TEdit keeps a backup of the previous file. Save only when the user asks for it. Returns save_path_required for a world without a .wld file of its own and file_changed when another program changed the file: the user must then save in the editor. Use get_status for instanceId and world identity. Pass nextRequestId as requestId, then poll get_operation.")]
    public CallToolResult Save(Guid instanceId, Guid requestId, Guid worldId, long worldRevision) =>
        Submit(instanceId, requestId, new(worldId, worldRevision), "save");

    [McpServerTool(Name = "undo", UseStructuredContent = true, OutputSchemaType = typeof(InspectionResult))]
    [Description("Undo the latest step in the editor's history, including steps the user made. Does not change the saved file. Returns nothing_to_undo at the start of the history. Use get_status for instanceId and world identity. Pass nextRequestId as requestId, then poll get_operation.")]
    public CallToolResult Undo(Guid instanceId, Guid requestId, Guid worldId, long worldRevision) =>
        Submit(instanceId, requestId, new(worldId, worldRevision), "undo");

    [McpServerTool(Name = "redo", UseStructuredContent = true, OutputSchemaType = typeof(InspectionResult))]
    [Description("Redo the next step in the editor's history. Returns nothing_to_redo at the end of the history. Use get_status for instanceId and world identity. Pass nextRequestId as requestId, then poll get_operation.")]
    public CallToolResult Redo(Guid instanceId, Guid requestId, Guid worldId, long worldRevision) =>
        Submit(instanceId, requestId, new(worldId, worldRevision), "redo");

    private CallToolResult Submit(Guid instance, Guid request, WorldRevision expected, string command)
    {
        if (!server.Preferences.AllowEdits || http.HttpContext?.Items[typeof(McpProfiles)] is not Guid owner)
            return InspectionResult.EditingDisabled();
        var hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { expected, command })));
        var admission = server.Operations.StartEdit(owner, instance, request, hash, ct => host.Run(command, expected, ct));
        return (admission.ErrorCode is string code ? InspectionResult.Error(code) : InspectionResult.Ok(admission.Operation!)).ToProtocol();
    }
}
