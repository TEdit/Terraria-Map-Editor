using System;
using System.IO;
using TEdit5.Services;

namespace TEdit5.ViewModels.Inspect;

public sealed partial class WorldExplorerViewModel
{
    // Retain only aggregate facts. No folder, title, cloud account or query text
    // is needed to distinguish a discovery problem from an empty results pane.
    private sealed class ScanSource
    {
        public bool Attempted, Missing, Inaccessible;
        public int Found;

        public string State => (Missing || Inaccessible) && Found > 0 ? "partial"
            : Inaccessible ? "inaccessible" : Missing ? "missing"
            : Found > 0 ? "ok" : Attempted ? "empty" : "none";

        public void Enumerate(string folder, Action<string> visit)
        {
            Attempted = true;
            // Directory.Exists also returns false on permission errors. Enumerate
            // directly so an inaccessible folder doesn't hide a readable sibling.
            try
            {
                foreach (string path in Directory.EnumerateFiles(folder)) visit(path);
            }
            catch (DirectoryNotFoundException) { Missing = true; }
            catch (Exception ex) when (Unavailable(ex)) { Inaccessible = true; }
        }
    }

    private static bool Unavailable(Exception ex) => ex is IOException or UnauthorizedAccessException
        or System.Security.SecurityException or ArgumentException or NotSupportedException;

    private sealed class ScanSummary
    {
        public readonly ScanSource Vanilla = new(), Mods = new(), Cloud = new(), Recent = new();

        public string Describe(bool selected, int cached, int total) =>
            $"folder={(selected ? "selected" : "default")} vanilla={Vanilla.State} local={Vanilla.Found} " +
            $"tmod={Mods.State} mods={Mods.Found} cloud={Cloud.State} cloudCount={Cloud.Found} " +
            $"recent={Recent.State} recentCount={Recent.Found} cached={cached} total={total}";
    }

    private string? _lastScan;
    private (bool Modded, bool Searching, bool Empty)? _lastFilter;
    private (bool Modded, bool Searching, bool Empty) FilterState =>
        (Modded, !string.IsNullOrWhiteSpace(Search), Visible.Length == 0);

    private string FilterSummary() => $"tab={(Modded ? "tmod" : "vanilla")} " +
        $"filter={(FilterState.Searching ? "on" : "off")} visible={Visible.Length}";

    private void ReportScan(string detail, Exception? error = null)
    {
        _lastFilter = FilterState;
        string key = error?.GetType().Name ?? detail;
        if (key == _lastScan) return;
        _lastScan = key;
        if (error == null) DesktopDiagnostics.Info("world.scan", detail);
        else DesktopDiagnostics.Warn("world.scan.failed", error);
    }

    private void ReportFilter()
    {
        // Report a change of tab, entering/leaving search, or crossing zero matches.
        // A keystroke that merely narrows the current result set is not an event.
        if (_lastFilter == null || _lastFilter == FilterState) return;
        _lastFilter = FilterState;
        DesktopDiagnostics.Info("world.filter", FilterSummary());
    }
}
