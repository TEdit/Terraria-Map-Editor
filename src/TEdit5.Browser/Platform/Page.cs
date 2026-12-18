using System;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using System.Threading.Tasks;

namespace TEdit5.Platform;

/// <summary>Imports from wwwroot/tedit.js.</summary>
[SupportedOSPlatform("browser")]
internal static partial class Page
{
    private const string Module = "tedit";
    // Resolved relative to _framework/dotnet.js.
    public static Task ImportAsync() => JSHost.ImportAsync(Module, "../tedit.js");

    [JSImport("listFiles", Module)]
    [return: JSMarshalAs<JSType.Promise<JSType.Any>>]
    private static partial Task<object> ListFilesCore();
    public static async Task<string[]> ListFilesAsync() =>
        Array.ConvertAll((object[])await ListFilesCore(), name => (string)name);

    [JSImport("loadFile", Module)] public static partial Task<double> LoadFileAsync(string path);
    [JSImport("fetchFile", Module)] public static partial Task FetchFileAsync(string url, int timeoutMs = 0);
    [JSImport("takeFile", Module)] public static partial byte[] TakeFile(string path);
    [JSImport("storeFile", Module)]
    public static partial Task StoreFileAsync(string path, [JSMarshalAs<JSType.MemoryView>] ArraySegment<byte> bytes, double modified);
    [JSImport("deleteFile", Module)] public static partial Task DeleteFileAsync(string path);
    [JSImport("download", Module)]
    public static partial void Download(string name, [JSMarshalAs<JSType.MemoryView>] Span<byte> bytes);
    [JSImport("openUrl", Module)] public static partial void OpenUrl(string url);
    [JSImport("setTitle", Module)] public static partial void SetTitle(string title);
    [JSImport("setLanguage", Module)] public static partial void SetLanguage(string code);
    [JSImport("setUnsaved", Module)] public static partial void SetUnsaved(bool value);
    [JSImport("keepStorage", Module)] public static partial Task<bool> KeepStorageAsync();
    [JSImport("system", Module)] public static partial string System();
    [JSImport("reload", Module)] public static partial void Reload();
    [JSImport("ready", Module)] public static partial void Ready();
    [JSImport("fail", Module)] public static partial void Fail(string message);
}
