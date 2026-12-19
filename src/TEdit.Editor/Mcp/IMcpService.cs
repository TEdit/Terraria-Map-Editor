using System;
using System.Threading.Tasks;

namespace TEdit.Mcp;

public sealed record McpPreferences(bool Enabled = false, int Port = 48190, bool AllowEdits = false, bool AllowScripts = false);

public interface IMcpService : IAsyncDisposable
{
    Task ApplyAsync(McpPreferences preferences);
    Task StartAsync(McpPreferences preferences) => ApplyAsync(preferences with { Enabled = true });
    Task StopAsync() => ApplyAsync(new());
}
