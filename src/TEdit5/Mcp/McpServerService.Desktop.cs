using System;
using System.Threading.Tasks;
using Avalonia.Threading;
using TEdit.Mcp.Scripting;
using TEdit5.ViewModels;

namespace TEdit.Mcp;

internal sealed partial class McpServerService : IAsyncDisposable
{
    internal McpServerService(MainWindowViewModel model, string directory)
        : this(new McpEditor(model), Dispatcher.UIThread, directory) { }

    public async ValueTask DisposeAsync() => await ApplyAsync(new McpPreferences());

    // Handle child modes before creating any window, game device or preferences.
    internal static bool TryRunCommand(string[] args, out int exitCode)
    {
        exitCode = 0;
        if (args is [AgentBridge.Argument, ..])
            exitCode = AgentBridge.RunAsync(args).GetAwaiter().GetResult();
        else if (args is [ScriptProtocol.WorkerArgument])
        {
            try { ScriptWorker.MainLoop(Console.OpenStandardInput(), Console.OpenStandardOutput()); }
            catch { exitCode = 1; }
        }
        else return false;
        return true;
    }
}
