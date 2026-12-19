using System;
using System.Threading.Tasks;
using System.Windows.Threading;
using TEdit.Scripting.Api;
using TEdit.Scripting.Engine;
using TEdit.ViewModel;

namespace TEdit.Scripting.Execution;

public sealed class WorldViewModelScriptHost(WorldViewModel worldViewModel, Dispatcher dispatcher) : IScriptExecutionHost
{
    public object? CurrentWorld => worldViewModel.CurrentWorld;

    public Task InvokeAsync(Action action)
    {
        if (dispatcher.CheckAccess())
        {
            action();
            return Task.CompletedTask;
        }
        return dispatcher.InvokeAsync(action).Task;
    }

    public ScriptApi CreateApi(ScriptExecutionContext context)
    {
        var vm = worldViewModel;
        var api = new ScriptApi(vm.CurrentWorld, vm.UndoManager, vm.Selection, context);
        api.Tools = new ToolsApi(new WpfScriptToolsHost(vm, dispatcher, () => api.CanLoad,
            () => api.BindWorld(vm.CurrentWorld, vm.UndoManager, vm.Selection, context), context.CancellationToken));
        return api;
    }

    public Task FinalizeExecutionAsync(ScriptApi api) => worldViewModel.FinalizeScriptExecutionAsync();
}
