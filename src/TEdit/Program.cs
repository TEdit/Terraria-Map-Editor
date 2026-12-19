using System;
using System.Diagnostics;
using TEdit.Services;
using Velopack;

namespace TEdit;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Agent mode starts before the application installs its resource resolver.
        TEdit.Editor.EditorText.Resolver = key => TEdit.Properties.Language.ResourceManager.GetString(key, TEdit.Properties.Language.Culture);
        if (Mcp.McpServerService.TryRunCommand(args, out var exitCode))
        {
            Environment.ExitCode = exitCode;
            return;
        }

        var totalSw = Stopwatch.StartNew();
        var sw = Stopwatch.StartNew();

        VelopackApp.Build().Run();
        Trace.WriteLine($"[Startup] VelopackApp.Run: {sw.ElapsedMilliseconds}ms");

        using var crashReport = CrashReportSession.Start(ErrorLogging.LogDirectory, ErrorLogging.Version);

        sw.Restart();
        var app = new App();
        Trace.WriteLine($"[Startup] new App() (static ctor): {sw.ElapsedMilliseconds}ms");

        sw.Restart();
        app.InitializeComponent();
        Trace.WriteLine($"[Startup] InitializeComponent: {sw.ElapsedMilliseconds}ms");

        Trace.WriteLine($"[Startup] Total before app.Run(): {totalSw.ElapsedMilliseconds}ms");

        app.Run();
        crashReport?.Discard();
    }
}
