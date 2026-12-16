using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Threading.Tasks;
using TEdit.Terraria;
using TEdit5.Platform;
using TEdit5.ViewModels;

namespace TEdit5.Services;

/// <summary>
/// Saves through the shared service into the page's private files, then keeps a copy in browser storage and
/// hands the user the result as a download. The download is the only copy outside the browser's control.
/// </summary>
internal sealed class BrowserDocumentService(EditorPreferences preferences) : IDocumentService
{
    private readonly DocumentService _files = new(preferences);

    public ObservableCollection<DocumentViewModel> Documents => _files.Documents;

    public Task<World> OpenAsync(string path, IProgress<ProgressChangedEventArgs> progress) => _files.OpenAsync(path, progress);

    public async Task SaveAsync(DocumentViewModel document, string path, IProgress<ProgressChangedEventArgs> progress,
        SaveTarget? target = null)
    {
        await _files.SaveAsync(document, path, progress, target);
        BrowserFiles.Download(path);
        string sidecar = DocumentService.SidecarPath(path);
        if (File.Exists(sidecar)) BrowserFiles.Download(sidecar);
        await BrowserFiles.SyncAsync();
    }

    public async Task AutosaveAsync(DocumentViewModel document, IProgress<ProgressChangedEventArgs> progress)
    {
        await _files.AutosaveAsync(document, progress);
        await BrowserFiles.SyncAsync();
    }
}
