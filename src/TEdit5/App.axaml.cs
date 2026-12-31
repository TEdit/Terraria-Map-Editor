using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Linq;
using TEdit5.Editor;
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit5.Views;
using TEdit.Editor;

namespace TEdit5;

public partial class App : Application
{
    public IServiceProvider Services { get; private set; } = null!;
    internal EditorPreferences? StartupPreferences { get; init; }

    public override void Initialize()
    {
        var preferences = StartupPreferences ?? EditorPreferences.Load();
        if (preferences.Language is { } locale)
        {
            try
            {
                var culture = System.Globalization.CultureInfo.GetCultureInfo(locale);
                System.Globalization.CultureInfo.CurrentUICulture = culture;
                System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = culture;
            }
            catch (System.Globalization.CultureNotFoundException error)
            {
                DesktopDiagnostics.Warn("preferences.language.failed", error);
                preferences.Language = null;
            }
        }
        TEdit.Terraria.LocalizationUiLabels.Resolver = TEdit.UiLabelResolver.Resolve;
        TEdit.Editor.EditorText.Resolver = key => TEdit.Properties.Language.ResourceManager.GetString(key, TEdit.Properties.Language.Culture);
        AvaloniaXamlLoader.Load(this);
        PlatformHost.Current.ConfigureApplication(this);

        var services = new ServiceCollection();

        // register view models
        services.AddSingleton<MainWindowViewModel>();

        // register editing tools
        services.AddSingleton<ToolSelectionViewModel>();
        services.AddSingleton<TilePicker>();
        services.AddSingleton<IDocumentService, DocumentService>();

        services.AddSingleton<IMouseTool, ArrowTool>();
        services.AddSingleton<IMouseTool, BrushTool>();
        services.AddSingleton<IMouseTool, ShapeTool>();
        services.AddSingleton<IMouseTool, HammerTool>();
        services.AddSingleton<IMouseTool, FillTool>();
        services.AddSingleton<IMouseTool, MorphTool>();
        services.AddSingleton<IMouseTool, SpriteTool>();
        services.AddSingleton<IMouseTool, PasteTool>();
        services.AddSingleton<IMouseTool, PointTool>();
        services.AddSingleton<IMouseTool, PickerTool>();
        services.AddSingleton<IMouseTool, PencilTool>();
        services.AddSingleton<IMouseTool, SelectTool>();

        services.AddSingleton(preferences);

        var serviceProvider = services.BuildServiceProvider();
        this.Resources[typeof(IServiceProvider)] = serviceProvider;
        Services = serviceProvider;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        var vm = Services.GetRequiredService<MainWindowViewModel>();
#if !TEDIT_ANDROID
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            bool standalone = System.Reflection.Assembly.GetEntryAssembly() == typeof(App).Assembly;
            var splash = standalone ? DesktopStartup.ShowSplash(vm.Preferences) : null;
            var window = new MainWindow
            {
                DataContext = vm
            };
            desktop.MainWindow = window;
            // Embedded hosts select their own world and template during Startup.
            if (standalone)
            {
                window.RestorePlacement(vm.Preferences);
#if !DEBUG
                DiagnosticConsent.Configure(vm.Preferences, AppContext.GetData("TEdit5.ApplicationInsightsKey") as string);
#endif
                DesktopDiagnostics.SetReporting(vm.Preferences.Reporting);
                desktop.Exit += (_, _) =>
                {
                    DesktopDiagnostics.SetReporting(null);
                    vm.Preferences.Reporting?.Dispose();
                };
                window.Opened += async (_, _) =>
                {
                    DesktopDiagnostics.Info("shell.ready");
                    splash?.Close();
                    _ = window.ShowTextureNoticeAsync(vm.Preferences, System.Threading.Tasks.Task.WhenAll(
                        AppTextures.Ready, AppTextures.ModsReady));
                    // Match the desktop editor's three-minute autosave only in the standalone editor.
                    var autosave = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(3) };
                    autosave.Tick += async (_, _) =>
                    {
                        // Camera state is independent of recovery copies and the world's dirty flag.
                        try { vm.SelectedDocument?.SaveCamera?.Invoke(); }
                        catch (Exception error) { DesktopDiagnostics.Warn("camera.save.failed", error); }
                        try { await vm.AutosaveAsync(); }
                        catch (Exception) { /* DocumentService records the sanitized autosave failure. */ }
                    };
                    window.Closed += (_, _) => autosave.Stop();
                    autosave.Start();
                    try { await vm.InitializeMcpAsync(); }
                    catch (Exception ex)
                    {
                        DesktopDiagnostics.Warn("mcp.start.failed", ex);
                        await DialogService.MessageAsync(window, TEdit.Properties.Language.common_error, ex.Message);
                    }
                    if (!window.IsVisible) return;
                    await DiagnosticConsent.OfferAsync(window, vm.Preferences);
                    if (!window.IsVisible) return;
                    await DesktopDiagnostics.OfferPreviousAsync(window, vm.Preferences);
                    if (!window.IsVisible) return;
                    await DesktopStartup.StartAsync(window, vm);
                    if (!window.IsVisible) return;
                    if (desktop.Args?.FirstOrDefault(arg => arg != "--wayland" && System.IO.File.Exists(arg)) is { } path)
                        await window.OpenPathAsync(path);
                    else if (vm.Preferences.ShowExplorerOnStart)
                        await window.OpenDialogAsync();
                };
            }
        }
        else
#endif
        if (ApplicationLifetime is IActivityApplicationLifetime activityLifetime)
        {
            activityLifetime.MainViewFactory = () => CreateSingleViewRoot(vm);
        }
        else if (ApplicationLifetime is ISingleViewApplicationLifetime singleViewPlatform)
        {
            singleViewPlatform.MainView = CreateSingleViewRoot(vm);
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static Avalonia.Controls.Control CreateSingleViewRoot(MainWindowViewModel vm)
    {
        var shell = new MainWindow
        {
            DataContext = vm
        };
        if (PlatformHost.Current.IsMobile)
            shell.Classes.Add("mobile");
        PlatformHost.Current.CustomizeMainWindow(shell);
        return PlatformHost.Current.WrapMainWindow(shell);
    }
}
