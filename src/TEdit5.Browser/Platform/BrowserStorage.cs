using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;
using TEdit.Properties;
using TEdit5.Services;

namespace TEdit5.Platform;

public sealed class BrowserFileType(string name)
{
    public string Name { get; } = name;
    public IReadOnlyList<string>? Patterns { get; set; }
}

public static class BrowserFileTypes
{
    public static BrowserFileType All => new("*.*") { Patterns = ["*"] };
    public static BrowserFileType TextPlain => new("TXT") { Patterns = ["*.txt"] };
    public static BrowserFileType ImageAll => new("PNG, JPEG, GIF, BMP, WebP")
        { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.gif", "*.bmp", "*.webp"] };
    public static BrowserFileType ImagePng => new("PNG") { Patterns = ["*.png"] };
    public static BrowserFileType ImageJpg => new("JPEG") { Patterns = ["*.jpg", "*.jpeg"] };
}

public sealed class BrowserOpenOptions
{
    public string? Title { get; set; }
    public BrowserFolder? SuggestedStartLocation { get; set; }
    public string? SuggestedFileName { get; set; }
    public bool AllowMultiple { get; set; }
    public IReadOnlyList<BrowserFileType>? FileTypeFilter { get; set; }
}

public sealed class BrowserSaveOptions
{
    public string? Title { get; set; }
    public BrowserFolder? SuggestedStartLocation { get; set; }
    public string? SuggestedFileName { get; set; }
    public string? DefaultExtension { get; set; }
    public bool? ShowOverwritePrompt { get; set; }
    public BrowserFileType? SuggestedFileType { get; set; }
    public IReadOnlyList<BrowserFileType>? FileTypeChoices { get; set; }
}

public sealed class BrowserFolderOptions
{
    public string? Title { get; set; }
    public BrowserFolder? SuggestedStartLocation { get; set; }
    public bool AllowMultiple { get; set; }
}

public sealed class BrowserFolder(string path) : IDisposable
{
    public string TryGetLocalPath() => path;
    public void Dispose() { }
}

/// <summary>A file in the page's private filesystem. Shared code reads and writes it by path.</summary>
public sealed class BrowserFile(string path) : IDisposable
{
    public string Name => System.IO.Path.GetFileName(path);
    public string TryGetLocalPath() => path;
    public Task<Stream> OpenReadAsync() => Task.FromResult<Stream>(File.OpenRead(path));
    public Task<Stream> OpenWriteAsync() => Task.FromResult<Stream>(File.Create(path));
    public void Dispose() { }
}

public sealed record BrowserSaveResult(BrowserFile? File, BrowserFileType? SelectedFileType);

/// <summary>
/// Opening copies the chosen files into the private filesystem. Saving asks for a name in the page, because
/// browsers neither report the chosen format nor expose a path. The finished file is then downloaded.
/// </summary>
public sealed class BrowserStorage(BrowserWindow owner)
{
    public async Task<IReadOnlyList<BrowserFile>> OpenFilePickerAsync(BrowserOpenOptions options)
    {
        var provider = WindowHost.Current?.Root?.StorageProvider ?? throw new InvalidOperationException("The page is not ready.");
        var types = options.FileTypeFilter ?? [];
        bool world = types.Any(t => t.Patterns?.Contains("*.wld") == true);
        var picked = await provider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
        {
            Title = options.Title,
            // A tModLoader world is a pair of files, and a page cannot read the neighbour of a chosen file.
            AllowMultiple = options.AllowMultiple || world,
            FileTypeFilter = types.Select(t => new Avalonia.Platform.Storage.FilePickerFileType(t.Name)
            {
                Patterns = world ? [.. t.Patterns ?? [], "*.twld"] : t.Patterns
            }).ToArray()
        });
        return await ImportAsync(picked);
    }

    /// <summary>Copies picked or dropped files in. Worlds join the saved library and come first in the result.</summary>
    internal static async Task<IReadOnlyList<BrowserFile>> ImportAsync(IEnumerable<IStorageItem> items)
    {
        var files = new List<(string Name, byte[] Bytes)>();
        foreach (var item in items)
        {
            using (item)
            {
                if (item is not Avalonia.Platform.Storage.IStorageFile file) continue;
                await using var source = await file.OpenReadAsync();
                using var copy = new MemoryStream();
                await source.CopyToAsync(copy);
                files.Add((BrowserFiles.SafeName(file.Name), copy.ToArray()));
            }
        }
        var result = BrowserFiles.Import(files).Select(path => new BrowserFile(path)).ToArray();
        // Failures are reported through StorageFailed. Opening does not wait for the browser's copy.
        _ = BrowserFiles.SyncAsync();
        return result;
    }

    public async Task<BrowserFile?> SaveFilePickerAsync(BrowserSaveOptions options) =>
        (await SaveFilePickerWithResultAsync(options)).File;

    public async Task<BrowserSaveResult> SaveFilePickerWithResultAsync(BrowserSaveOptions options)
    {
        var dialog = new SaveNameDialog(options);
        while (await dialog.ShowDialog<bool>(owner))
        {
            string name = BrowserFiles.SafeName(dialog.FileName);
            bool world = name.EndsWith(".wld", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith(".world", StringComparison.OrdinalIgnoreCase);
            string path = world ? Path.Combine(BrowserFiles.WorldFolder, name) : BrowserFiles.Outgoing(name);
            if (world && File.Exists(path) && !await DialogService.ConfirmAsync(owner, options.Title ?? "",
                string.Format(Language.browser_overwrite_prompt, name)))
            {
                dialog = new SaveNameDialog(options) { FileName = name };
                continue;
            }
            return new(new BrowserFile(path), dialog.SelectedType);
        }
        return new(null, null);
    }

    // Pages cannot write to a folder on disk. Callers treat an empty result as a cancelled dialog.
    public Task<IReadOnlyList<BrowserFolder>> OpenFolderPickerAsync(BrowserFolderOptions options) =>
        Task.FromResult<IReadOnlyList<BrowserFolder>>([]);

    public Task<BrowserFolder?> TryGetFolderFromPathAsync(string path) => Task.FromResult<BrowserFolder?>(new(path));
    public Task<BrowserFolder?> TryGetFolderFromPathAsync(Uri path) => Task.FromResult<BrowserFolder?>(new(path.LocalPath));
}

public sealed class BrowserLauncher
{
    public Task<bool> LaunchDirectoryInfoAsync(DirectoryInfo directory) => Task.FromResult(false);
    public Task<bool> LaunchUriAsync(Uri uri)
    {
        Page.OpenUrl(uri.AbsoluteUri);
        return Task.FromResult(true);
    }
}
