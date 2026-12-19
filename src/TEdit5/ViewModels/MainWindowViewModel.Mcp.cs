using System.Threading.Tasks;
using TEdit.Mcp;

namespace TEdit5.ViewModels;

public partial class MainWindowViewModel
{
    // Merely opening Settings must not create a host or access the credential store.
    internal McpServerService? McpServer { get; private set; }

    internal Task InitializeMcpAsync() =>
        Preferences.McpServer.Enabled ? ApplyMcpAsync(Preferences.McpServer) : Task.CompletedTask;

    internal async Task ApplyMcpAsync(McpPreferences requested)
    {
        if (!requested.Enabled && McpServer == null) return;
        McpServer ??= new McpServerService(new McpEditor(this), McpServerService.UserDirectory);
        await McpServer.ApplyAsync(requested);
    }

    internal async Task ShutdownMcpAsync()
    {
        if (McpServer is not { } server) return;
        McpServer = null;
        await server.DisposeAsync();
    }
}
