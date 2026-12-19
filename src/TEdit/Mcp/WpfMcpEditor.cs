using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using TEdit.Editor;
using TEdit.Editor.Session;
using TEdit.Editor.Undo;
using TEdit.Scripting.Execution;
using TEdit.Terraria;
using TEdit.Terraria.Objects;
using TEdit.ViewModel;

namespace TEdit.Mcp;

internal sealed class WpfMcpEditor(WorldViewModel vm, Dispatcher dispatcher) : IMcpEditorHost
{
    public string ExecutableName => "TEdit.exe";
    public World CurrentWorld => vm.CurrentWorld;
    public ISelection Selection => vm.Selection;
    public UndoManager UndoManager => vm.UndoManager;
    public IReadOnlyList<SpriteSheet>? SpriteSheets => null;
    public IMcpMapView Map { get; } = new WpfMapView(vm);
    public bool IsBusy => vm.WorldOperations.IsBusy;
    public bool HasUnsavedUserChanges => vm.HasUnsavedUserChanges;
    public WorldRevision? Revision => vm.WorldOperations.GetRevision(vm.CurrentWorld);
    public CancellationToken ActiveCancellation => vm.WorldOperations.ActiveCancellation;
    public OperationRejection TryAcquire(bool mutation, WorldRevision? expected, out McpLease? lease, string name)
    {
        var rejection = vm.WorldOperations.TryAcquire(mutation, expected, out var inner, name);
        lease = inner == null ? null : new(inner, inner.Enter);
        return rejection;
    }

    public Task<T> InvokeAsync<T>(Func<T> action, CancellationToken token, bool background = false) =>
        dispatcher.InvokeAsync(action, background ? DispatcherPriority.Background : DispatcherPriority.Normal, token).Task;
    public async Task YieldAsync() => await Dispatcher.Yield(DispatcherPriority.Background);

    public object PendingPrompts() => App.DialogService.PendingEditorPrompts();
    public bool DismissPrompt(Guid id) => App.DialogService.DismissEditorPrompt(id);
    public async Task<WorldLoadResult> LoadAsync(string path, CancellationToken token) =>
        await vm.LoadWorldCoreAsync(path, unattended: true) switch
        {
            WorldViewModel.WorldLoadResult.Loaded => WorldLoadResult.Loaded,
            WorldViewModel.WorldLoadResult.Busy => WorldLoadResult.Busy,
            WorldViewModel.WorldLoadResult.ConfirmationRequired => WorldLoadResult.ConfirmationRequired,
            _ => WorldLoadResult.Failed
        };

    public Task<string?> SaveUnattendedAsync() => vm.SaveUnattendedAsync();
    public Task<int> ReplayHistoryAsync(int position) => vm.ReplayHistoryAsync(position);
    public Task FinalizeScriptExecutionAsync(string label) => vm.FinalizeScriptExecutionAsync(label);
    public void Detach() { }
}
