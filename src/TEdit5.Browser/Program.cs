using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Browser;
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
            Exception? storage = null;
            // Restore before the first preference read. Private windows can refuse storage; editing still works.
            try { await BrowserFiles.RestoreAsync(); }
            catch (Exception error) { storage = error; }
            DesktopDiagnostics.Start();
            await AppBuilder.Configure(() => new App { StorageError = storage })
                .WithInterFont()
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
