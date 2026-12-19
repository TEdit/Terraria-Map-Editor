using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Threading.Tasks;
using TEdit.Editor.Session;
using TEdit.Terraria;
using TEdit5.ViewModels;

namespace TEdit5.Services;

public interface IDocumentService
{
    SessionFiles Files { get; }
    ObservableCollection<DocumentViewModel> Documents { get; }
    Task SaveAsync(DocumentViewModel document, WorldSave save, IProgress<ProgressChangedEventArgs> progress);
    Task SaveAsync(DocumentViewModel document, string path, IProgress<ProgressChangedEventArgs> progress, SaveTarget? target = null) =>
        SaveAsync(document, new WorldSave(path, target), progress);
    Task AutosaveAsync(DocumentViewModel document, IProgress<ProgressChangedEventArgs> progress) =>
        throw new NotSupportedException();
}

public sealed class DocumentService : IDocumentService
{
    private static string DataDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TEdit5");
    public static string AutosaveDirectory => Path.Combine(DataDirectory, "autosave");
    public static string BackupDirectory => Path.Combine(DataDirectory, "backups");

    public static string CanonicalPath(string path) => SessionFiles.CanonicalPath(path);
    public static string SidecarPath(string path) => SessionFiles.SidecarPath(path);
    public static bool CanSaveInPlace(DocumentViewModel document) => SessionFiles.CanSaveInPlace(document.Session);

    public ObservableCollection<DocumentViewModel> Documents { get; } = [];

    private readonly EditorPreferences _preferences;
    private readonly string _autosaves;
    private readonly string? _backups;

    public DocumentService(EditorPreferences? preferences = null)
        : this(preferences ?? new(), AutosaveDirectory, preferences?.Persist == true ? BackupDirectory : null) { }

    internal DocumentService(EditorPreferences preferences, string autosaves, string? backups)
    {
        _preferences = preferences;
        _autosaves = autosaves;
        _backups = backups;
    }

    public SessionFiles Files => new(_autosaves, _backups ?? BackupDirectory, _preferences.MaxBackups,
        snapshotOnOpen: _backups != null, log: (code, error) =>
        {
            if (error == null) DesktopDiagnostics.Info(code, "status=ok");
            else DesktopDiagnostics.Warn(code, error);
        });

    public Task<World> OpenAsync(string path, IProgress<ProgressChangedEventArgs> progress) =>
        Files.OpenAsync(path, progress);

    public Task SaveAsync(DocumentViewModel document, string path, IProgress<ProgressChangedEventArgs> progress, SaveTarget? target = null) =>
        SaveAsync(document, new WorldSave(path, target), progress);

    public async Task SaveAsync(DocumentViewModel document, WorldSave save, IProgress<ProgressChangedEventArgs> progress)
    {
        await Files.SaveAsync(document.Session, save, progress);
        document.OnSaved();
    }

    public Task AutosaveAsync(DocumentViewModel document, IProgress<ProgressChangedEventArgs> progress) =>
        Files.AutosaveAsync(document.Session, progress);
}
