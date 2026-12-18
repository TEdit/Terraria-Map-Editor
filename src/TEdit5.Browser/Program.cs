using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Browser;
using Avalonia.Media;
using ReactiveUI.Avalonia;
using TEdit5.Platform;
using TEdit5.Services;

namespace TEdit5;

internal static class Program
{
    private static async Task Main()
    {
        await Page.ImportAsync();
        try
        {
            await Task.WhenAll(InstallAsync("data/Vanilla.tpack", "Content/Vanilla.tpack"),
                InstallAsync("data/MapColors.xml", "MapColors.xml"));
            BrowserFiles.CreateUserFolders();
            ViewModels.Inspect.WorldExplorerViewModel.HostSystem = Page.System();
            Exception? storage = null;
            // Restore before the first preference read. Private windows can refuse storage; editing still works.
            try { await BrowserFiles.RestoreAsync(); }
            catch (Exception error) { storage = error; }
            DesktopDiagnostics.Start();
            var preferences = EditorPreferences.Load();
            var culture = BrowserFonts.ResolveLanguage(preferences);
            var fonts = await BrowserFonts.LoadAsync(culture.Name);
            if (fonts.Failed)
            {
                Console.Error.WriteLine($"Falling back to 'en' for this session because the web font for '{culture.Name}' failed to load.");
                BrowserFonts.UseEnglish();
            }
            else
            {
                if (!string.IsNullOrWhiteSpace(preferences.Language)) Page.SetLanguage(culture.Name);
                CultureInfo.CurrentUICulture = culture;
                CultureInfo.DefaultThreadCurrentUICulture = culture;
            }

            await AppBuilder.Configure(() => new App
                {
                    StorageError = storage,
                    StartupPreferences = preferences,
                    StartupFonts = fonts
                })
                .WithInterFont()
                .With(new FontManagerOptions
                {
                    DefaultFamilyName = "fonts:Inter#Inter",
                    FontFallbacks = fonts.BuildFallbacks()
                })
                .ConfigureFonts(fonts.Register)
                .LogToTrace()
                .UseReactiveUI(_ => { })
                .StartBrowserAppAsync("app");
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            Page.Fail(error.Message);
        }
    }

    private static async Task InstallAsync(string url, string path)
    {
        await Page.FetchFileAsync(url);
        path = Path.Combine(AppContext.BaseDirectory, path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, Page.TakeFile(url));
    }
}
