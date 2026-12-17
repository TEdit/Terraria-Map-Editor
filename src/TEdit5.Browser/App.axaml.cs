using System;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using TEdit.Editor;
using TEdit.Properties;
using TEdit5.Editor;
using TEdit5.Platform;
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit5.Views;

namespace TEdit5;

public partial class App : Application
{
    public IServiceProvider Services { get; private set; } = null!;
    internal Exception? StorageError { get; init; }
    private string? _storedPreferences;

    public override void Initialize()
    {
        var preferences = EditorPreferences.Load();
        // Each backup is a full copy of a world, and browsers limit how much a site may store.
        preferences.MaxBackups = Math.Min(preferences.MaxBackups, 3);
        // Covers both a stored choice and the browser's own language.
        if (!MainWindow.CanDisplay(preferences.Language ?? CultureInfo.CurrentUICulture.Name)) preferences.Language = "en";
        if (preferences.Language is { } locale)
        {
            try
            {
                var culture = CultureInfo.GetCultureInfo(locale);
                CultureInfo.CurrentUICulture = culture;
                CultureInfo.DefaultThreadCurrentUICulture = culture;
                Page.SetLanguage(locale);
            }
            catch (CultureNotFoundException error)
            {
                DesktopDiagnostics.Warn("preferences.language.failed", error);
                preferences.Language = null;
            }
        }
        TEdit.Terraria.LocalizationUiLabels.Resolver = TEdit.UiLabelResolver.Resolve;
        AvaloniaXamlLoader.Load(this);

        // Keep these registrations in step with ../TEdit5/App.axaml.cs.
        var services = new ServiceCollection();
        services.AddSingleton<MainWindowViewModel>();
        services.AddSingleton<ToolSelectionViewModel>();
        services.AddSingleton<TilePicker>();
        services.AddSingleton<IDocumentService, BrowserDocumentService>();
        services.AddSingleton<IMouseTool, ArrowTool>();
        services.AddSingleton<IMouseTool, BrushTool>();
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
        Services = services.BuildServiceProvider();
        Resources[typeof(IServiceProvider)] = Services;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is ISingleViewApplicationLifetime page)
        {
            // No installed game folder and no mod folders: textures come only from the bundled Vanilla.tpack.
            AppTextures.Start(null, TEdit.Configuration.TexturePaths.CacheDirectory, []);
            var model = Services.GetRequiredService<MainWindowViewModel>();
            var host = new WindowHost();
            var window = new MainWindow { DataContext = model };
            window.RemoveDesktopCommands();
            window.Opened += async (_, _) => await StartAsync(window, model);
            host.AddHandler(DragDrop.DropEvent, async (_, args) => await DropAsync(window, args));
            page.MainView = host;
            window.Show();
        }
        base.OnFrameworkInitializationCompleted();
    }

    private async Task StartAsync(MainWindow window, MainWindowViewModel model)
    {
        DesktopDiagnostics.Info("shell.ready");
        Page.Ready();
        model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(model.WindowTitle)) Page.SetTitle(model.WindowTitle);
        };
        Page.SetTitle(model.WindowTitle);
        BrowserFiles.StorageFailed += error => _ = ReportStorageAsync(window, error);
        Every(1, () =>
        {
            Page.SetUnsaved(model.SelectedDocument?.IsModified == true || !model.IsIdle);
            BrowserFiles.PollDownloads(model.IsIdle);
            return Task.CompletedTask;
        });
        // The desktop app stores settings when its window closes. A page gets no such moment, so check for changes.
        Every(5, async () =>
        {
            if (!model.IsIdle) return;
            StorePreferences(model);
            await BrowserFiles.SyncAsync();
        });
        Every(180, async () =>
        {
            model.SelectedDocument?.SaveCamera?.Invoke();
            await model.AutosaveAsync();
        });
        _ = window.ShowTextureNoticeAsync(model.Preferences, AppTextures.Ready);
        if (StorageError != null) await ReportStorageAsync(window, StorageError);
        if (model.Preferences.ShowExplorerOnStart) await window.OpenDialogAsync();
    }

    private static void Every(int seconds, Func<Task> action)
    {
        bool running = false;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        timer.Tick += async (_, _) =>
        {
            if (running) return;
            running = true;
            try { await action(); }
            catch (Exception error) { DesktopDiagnostics.Warn("browser.timer.failed", error); }
            finally { running = false; }
        };
        timer.Start();
    }

    private void StorePreferences(MainWindowViewModel model)
    {
        model.ToolSelection.CapturePreferences(model.Preferences);
        string current = JsonSerializer.Serialize(model.Preferences, EditorJsonContext.Default.EditorPreferences);
        if (current == _storedPreferences) return;
        model.Preferences.Save();
        _storedPreferences = current;
    }

    private static Task ReportStorageAsync(MainWindow window, Exception error) => DialogService.MessageAsync(window,
        Language.common_error, string.Format(Language.browser_storage_failed, error.Message));

    // The shared handler needs a path on disk, which the browser never reveals. Copy the files in instead.
    private static async Task DropAsync(MainWindow window, DragEventArgs args)
    {
        if (args.DataTransfer.TryGetFiles() is not { Length: > 0 } files || !window.IsActive) return;
        try
        {
            if ((await BrowserStorage.ImportAsync(files)).FirstOrDefault()?.TryGetLocalPath() is { } path)
                await window.OpenPathAsync(path);
        }
        catch (Exception error)
        {
            await DialogService.MessageAsync(window, Language.common_error, error.Message);
        }
    }
}
