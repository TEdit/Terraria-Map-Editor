using Avalonia;
using ReactiveUI.Avalonia;
using System;
using TEdit5.Controls.WorldRenderEngine;
using TEdit5.Services;

namespace TEdit5;

class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Agent mode starts before the application installs its resource resolver.
        TEdit.Editor.EditorText.Resolver = key => TEdit.Properties.Language.ResourceManager.GetString(key, TEdit.Properties.Language.Culture);
        if (TEdit.Mcp.McpServerService.TryRunCommand(args, out var code))
        {
            Environment.ExitCode = code;
            return;
        }
        // Handle installer callbacks before graphics startup. Apply updates only on an approved restart.
        Velopack.VelopackApp.Build().SetAutoApplyOnStartup(false).Run();
        DesktopDiagnostics.Start();
        Environment.ExitCode = RunDesktop(args);
        DesktopDiagnostics.Stop(Environment.ExitCode);
    }

    private static int RunDesktop(string[] args)
    {
        bool wayland = OperatingSystem.IsLinux() && Array.IndexOf(args, "--wayland") >= 0;
        DesktopDiagnostics.Info("graphics.start", wayland ? "renderer=desktopgl backend=wayland" : "renderer=desktopgl backend=auto");
        // Initialize MonoGame's UI thread and adapter discovery without running its game loop.
        using var platform = new Microsoft.Xna.Framework.Game();
        DesktopDiagnostics.Info("graphics.platform.ready");
        try
        {
            var app = BuildAvaloniaApp().AfterSetup(_ =>
            {
                DesktopDiagnostics.Info("avalonia.ready");
                AppTextures.Start();
            });
            return DesktopGlSurface.StartDesktop(app, wayland, args);
        }
        finally { AppTextures.Shutdown(); }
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
