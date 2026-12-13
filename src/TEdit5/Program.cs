using Avalonia;
using ReactiveUI.Avalonia;
using System;
using TEdit5.Controls.WorldRenderEngine;

namespace TEdit5;

class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (TEdit.Mcp.McpServerService.TryRunCommand(args, out var code))
        {
            Environment.ExitCode = code;
            return;
        }
        // Handle installer callbacks before graphics startup. Apply updates only on an approved restart.
        Velopack.VelopackApp.Build().SetAutoApplyOnStartup(false).Run();
        // Initialize MonoGame's UI thread and adapter discovery without running its game loop.
        using var platform = new Microsoft.Xna.Framework.Game();
        bool wayland = OperatingSystem.IsLinux() && Array.IndexOf(args, "--wayland") >= 0;
        try
        {
            var app = BuildAvaloniaApp().AfterSetup(_ => Services.AppTextures.Start());
            Environment.ExitCode = DesktopGlSurface.StartDesktop(app, wayland, args);
        }
        finally { Services.AppTextures.Shutdown(); }
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
    {
        return AppBuilder.Configure<App>()
                .UsePlatformDetect()
                .WithInterFont()
                .LogToTrace()
                .UseReactiveUI(builder => { });
    }
}
