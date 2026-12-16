// Browser counterparts of desktop services that shared code names: updates, MCP and crash reporting.
// None of them exist in a page, so these types only report that state.
using System;
using System.Threading.Tasks;
using TEdit.ViewModel;
using TEdit5.ViewModels;
using TEdit5.Views;

namespace TEdit.Mcp
{
    /// <summary>Matches the stored schema, so preferences stay interchangeable with the desktop app.</summary>
    public sealed record McpPreferences(bool Enabled = false, int Port = 48190, bool AllowEdits = false, bool AllowScripts = false);
}

namespace TEdit5.Services
{
    internal static class DesktopStartup
    {
        internal enum Distribution { Installed, Zip, Flatpak, Unsupported }
        internal static Distribution CurrentDistribution => Distribution.Unsupported;
        internal static UpdateChannel DefaultUpdateChannel() => UpdateChannel.Stable;
        internal static Task CheckForUpdatesAsync(MainWindow owner, MainWindowViewModel model) => Task.CompletedTask;
    }

    internal sealed record PortableRelease(string Version, Uri Download);

    /// <summary>Never created: the browser app does not configure reporting, so nothing leaves the page.</summary>
    internal sealed class ApplicationInsightsTransport(Guid key) : IDiagnosticTransport
    {
        public Guid Key { get; } = key;
        public void TrackException(DiagnosticReport report) { }
        public void Dispose() { }
    }
}

namespace TEdit5.ViewModels
{
    public partial class MainWindowViewModel
    {
        internal object? McpServer => null;
        internal Task ShutdownMcpAsync() => Task.CompletedTask;
    }
}
