using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Templates;
using TEdit5.Controls.WorldRenderEngine;
using ReactiveUI.Avalonia;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit5.ViewModels;

namespace TEdit5.RenderSpike;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        World? world = null;
        bool wayland = false;
        bool editor = false;
        bool split = false;
        int tileSize = 8;
        string? images = null;
        string mode = "view";
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--world" when i + 1 < args.Length:
                    var (loaded, error) = World.LoadWorld(args[++i]);
                    if (error != null) throw error;
                    world = loaded;
                    Console.WriteLine($"World {world.TilesWide} x {world.TilesHigh}");
                    break;
                case "--core": DesktopGlSurface.RequireCoreProfile = true; break;
                case "--wayland" when OperatingSystem.IsLinux(): wayland = true; break;
                case "--editor": editor = true; break;
                case "--split": split = true; break;
                case "--dense": tileSize = 4; break;
                case "--long": Measurement.LongRun = true; break;
                case "--full" when i + 1 < args.Length:
                    images = Path.Combine(args[++i], "Images");
                    if (!File.Exists(Path.Combine(images, "Tiles_0.xnb")))
                    {
                        Console.Error.WriteLine($"Missing Terraria content in {images}");
                        return 2;
                    }
                    break;
                case "--bench" or "--monogame" or "--check" or "--preview-check" when mode == "view": mode = args[i]; break;
                default:
                    Console.Error.WriteLine("Usage: [--world file.wld] [--editor] [--bench | --monogame | --check | --preview-check] [--long] [--dense] [--split | --full Content] [--wayland (Linux)] [--core]");
                    return 2;
            }
        }

        if ((editor || wayland) && mode == "--monogame")
            throw new ArgumentException("--editor and --wayland only apply to Avalonia windows.");
        if (editor && mode is "--bench" or "--check" && world == null)
            throw new ArgumentException("An editor benchmark or check requires --world.");
        if (images != null && (world == null || split || mode is not ("--monogame" or "--bench")))
            throw new ArgumentException("--full requires --world and a benchmark, and excludes --split.");
        if (mode == "--preview-check")
        {
            var app = AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().UseReactiveUI(_ => { })
                .AfterSetup(b => PreviewChecks.Configure((App)b.Instance!));
            try { return DesktopGlSurface.StartDesktop(app, wayland, []); }
            finally { Services.AppTextures.Shutdown(); }
        }
        var scene = new Scene(world, tileSize);
        Console.WriteLine($"Starting tile size {tileSize} px");
        if (!editor || mode == "--bench")
            Console.WriteLine(images ?? (split ? "Two textures" : "Single atlas"));
        if (mode == "--monogame")
        {
            using var game = new ReferenceGame(scene, split, images);
            game.Run();
            return 0;
        }

        if (mode == "--check")
        {
            Checks.Run(scene);
            if (!editor) return 0;
        }

        using var platform = new Microsoft.Xna.Framework.Game();
        bool benchmark = mode == "--bench";
        Control Viewport(World? doc) => new DesktopGlViewport(new Scene(doc, tileSize), split, images, benchmark);
        var builder = editor
            ? AppBuilder.Configure(() => new App { StartupPreferences = mode == "--check" ? new Services.EditorPreferences() : null })
                .UsePlatformDetect().WithInterFont().UseReactiveUI(_ => { })
                .AfterSetup(b => ConfigureEditor((App)b.Instance!, world, benchmark ? Viewport : null, mode == "--check"))
            : AppBuilder.Configure(() => new SpikeApp(world, Viewport, benchmark)).UsePlatformDetect();
        if (editor && mode == "view") builder.AfterSetup(_ => Services.AppTextures.Start());
        try { return DesktopGlSurface.StartDesktop(builder, wayland, []); }
        finally { Services.AppTextures.Shutdown(); }
    }

    private static void ConfigureEditor(App app, World? world, Func<World?, Control>? viewport, bool check)
    {
        if (app.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
            throw new NotSupportedException("The editor preview requires a desktop application.");
        desktop.Startup += (_, _) =>
        {
            var window = desktop.MainWindow!;
            var host = window.FindControl<ContentControl>("GameHost")
                ?? throw new InvalidOperationException("The editor preview requires GameHost.");
            // Avalonia can request the template while the shell clears its selection.
            if (viewport != null)
                host.ContentTemplate = new FuncDataTemplate<DocumentViewModel>((doc, _) =>
                    doc is null ? null : viewport(doc.World));
            if (world == null) return;
            var vm = (MainWindowViewModel)window.DataContext!;
            // The shell saves Preferences.Layers on close. Never persist test toggles.
            if (check) vm.ToolSelection.Layers = new LayerSettings();
            var doc = new DocumentViewModel(world, vm.ToolSelection, vm.ToolSelection.TilePicker);
            if (check)
            {
                doc.FilePath = "camera-check.wld";
                vm.Preferences.WorldViews.SaveState(doc.FilePath, -10, -20, 1.125f);
            }
            vm.ReplaceDocument(doc);
            if (check) Checks.VerifyEditor(window, host, doc);
        };
    }

    private sealed class SpikeApp(World? world, Func<World?, Control> viewport, bool benchmark) : Application
    {
        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                var window = new Window
                {
                    Title = Language.ResourceManager.GetString(
                        benchmark ? "renderer_benchmark_title" : "renderer_preview_title", Language.Culture)!,
                    Width = Scene.Width, Height = Scene.Height,
                    Content = viewport(world)
                };
                window.Opened += (_, _) =>
                {
                    Console.WriteLine($"Avalonia {window.TryGetPlatformHandle()?.HandleDescriptor}, scale {window.RenderScaling}");
                    if (!benchmark) return;
                    window.Width = Scene.Width / window.RenderScaling;
                    window.Height = Scene.Height / window.RenderScaling;
                };
                desktop.MainWindow = window;
            }
            base.OnFrameworkInitializationCompleted();
        }
    }
}
