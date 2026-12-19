using TEdit.Editor.Session;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Threading.Tasks;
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

    public SessionFiles Files => _files.Files;
    public ObservableCollection<DocumentViewModel> Documents => _files.Documents;

    public async Task SaveAsync(DocumentViewModel document, WorldSave save, IProgress<ProgressChangedEventArgs> progress)
    {
        await _files.SaveAsync(document, save, progress);
        string path = save.Path;
        BrowserFiles.Download(path);
        string sidecar = DocumentService.SidecarPath(path);
        if (File.Exists(sidecar)) BrowserFiles.Download(sidecar);
        await BrowserFiles.SyncAsync();
    }

    public Task AutosaveAsync(DocumentViewModel document, IProgress<ProgressChangedEventArgs> progress) =>
        Files.AutosaveAsync(document.Session, progress, BrowserFiles.SyncAsync);
}
