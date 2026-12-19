using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using TEdit.Editor;
using TEdit.Editor.Session;
using TEdit.Editor.Undo;
using TEdit.Geometry;
using TEdit.Scripting.Execution;
using TEdit.Terraria;
using TEdit.Terraria.Objects;

namespace TEdit.Mcp;

internal interface IMcpEditorHost
{
    string ExecutableName { get; }
    World CurrentWorld { get; }
    ISelection Selection { get; }
    UndoManager UndoManager { get; }
    IReadOnlyList<SpriteSheet>? SpriteSheets { get; }
    IMcpMapView Map { get; }
    bool IsBusy { get; }
    bool HasUnsavedUserChanges { get; }
    WorldRevision? Revision { get; }
    CancellationToken ActiveCancellation { get; }
    OperationRejection TryAcquire(bool mutation, WorldRevision? expected, out McpLease? lease, string name);
    Task<T> InvokeAsync<T>(Func<T> action, CancellationToken token, bool background = false);
    Task YieldAsync();
    object PendingPrompts();
    bool DismissPrompt(Guid id);
    Task<WorldLoadResult> LoadAsync(string path, CancellationToken token);
    Task<string?> SaveUnattendedAsync();
    Task<int> ReplayHistoryAsync(int position);
    Task FinalizeScriptExecutionAsync(string label);
    void Detach();
}

internal sealed class McpLease(IDisposable lease, Func<IDisposable> enter) : IDisposable
{
    public IDisposable Enter() => enter();
    public void Dispose() => lease.Dispose();
}

internal interface IMcpMapView
{
    bool IsBusy { get; }
    bool IsCaptureBusy => false;
    object GetView();
    object SetView(int x, int y, float zoom);
    object SetOption(string option, bool enabled);
    Task<byte[]?> CaptureAsync(RectangleInt32 area, int scale, CancellationToken token);
}
