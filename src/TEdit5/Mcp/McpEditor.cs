using TEdit.Editor.Session;
using System;
using System.ComponentModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using TEdit.Editor;
using TEdit.Editor.Undo;
using TEdit.Properties;
using TEdit.Scripting.Execution;
using TEdit.Terraria;
using TEdit.Terraria.IO;
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit.Terraria.Objects;

namespace TEdit.Mcp;

// The same revision and operation checks guard local edits, remote drawing and
// script requests. Track only the currently inspected document while serving.
internal sealed class McpEditor(MainWindowViewModel model) : IMcpEditorHost
{
    public string ExecutableName => OperatingSystem.IsWindows() ? "TEdit5.exe" : "TEdit5";
    public IMcpMapView Map => new DocumentMapView(WorldOperations.Document!);
    public bool IsBusy => WorldOperations.IsBusy;
    public bool HasUnsavedUserChanges => model.HasUnsavedUserChanges;
    public WorldRevision? Revision => WorldOperations.Revision;
    public CancellationToken ActiveCancellation => WorldOperations.ActiveCancellation;
    public OperationRejection TryAcquire(bool mutation, WorldRevision? expected, out McpLease? lease, string name)
    {
        var rejection = WorldOperations.TryAcquire(mutation, expected, out var inner, name);
        lease = inner == null ? null : new(inner, inner.Enter);
        return rejection;
    }

    public async Task<T> InvokeAsync<T>(Func<T> action, CancellationToken token, bool background = false) =>
        await Dispatcher.UIThread.InvokeAsync(action, background ? DispatcherPriority.Background : DispatcherPriority.Normal, token);
    public async Task YieldAsync() => await Dispatcher.Yield(DispatcherPriority.Background);
    public object PendingPrompts() => DialogService.PendingEditorPrompts();
    public bool DismissPrompt(Guid id) => DialogService.DismissEditorPrompt(id);
    public Task<WorldLoadResult> LoadAsync(string path, CancellationToken token) =>
        model.LoadWorldCoreAsync(path, unattended: true, cancellation: token);

    public DocumentOperations WorldOperations { get; } = new(model);
    public World CurrentWorld => WorldOperations.Document!.World;
    public ISelection Selection => WorldOperations.Document!.Selection;
    public UndoManager UndoManager => WorldOperations.Document!.UndoManager;

    public System.Collections.Generic.IReadOnlyList<SpriteSheet> SpriteSheets
    {
        get
        {
            Dispatcher.UIThread.VerifyAccess();
            var doc = WorldOperations.Document!;
            return doc.Inspection.GetSprites(doc).AllSheets;
        }
    }

    public async Task FinalizeScriptExecutionAsync(string label)
    {
        var document = WorldOperations.Document!;
        await document.UndoManager.SaveUndoAsync(label);
        document.NotifyRegion(0, 0, document.World.TilesHigh, document.World.TilesWide);
    }

    public async Task<string?> SaveUnattendedAsync()
    {
        var document = WorldOperations.Document!;
        var refusal = WorldSave.TryUnattended(document.Session, out var save);
        if (refusal == SaveRefusal.PathRequired) return "save_path_required";
        if (refusal == SaveRefusal.FileChanged) return "file_changed";
        try { await model.RunAsync(progress => model.DocumentService.SaveAsync(document, save!, progress)); }
        catch (WorldFileChangedException) { return "file_changed"; }
        // The new timestamp and file revision are already saved.
        WorldOperations.AcceptPropertyChanges();
        return null;
    }

    public Task<int> ReplayHistoryAsync(int position)
    {
        int changed = WorldOperations.Document!.ReplayHistory(position);
        // History tracks these changes, so undoing to the saved step must leave the world unmodified.
        WorldOperations.AcceptPropertyChanges();
        return Task.FromResult(changed);
    }

    public void Detach() => WorldOperations.Detach();
}

internal sealed class DocumentOperations(MainWindowViewModel model)
{
    private WorldOperationCoordinator Gate => model.ToolSelection.Operations;
    private DocumentViewModel? _document;
    private WorldChangeTracker? _tracker;
    private bool _propertyChanged;
    internal CancellationToken ActiveCancellation => Gate.ActiveCancellation;

    internal DocumentViewModel? Document
    {
        get
        {
            if (ReferenceEquals(model.SelectedDocument, _document)) return _document;
            Detach();
            if (model.SelectedDocument is { } doc)
            {
                _document = doc;
                model.PropertyChanged += ModelChanged;
                doc.TilesChanged += TilesChanged;
                _tracker = new WorldChangeTracker(doc.World, () =>
                {
                    if (Gate.IsBusy) _propertyChanged = true;
                    else Gate.NotifyMutation();
                });
            }
            return _document;
        }
    }

    internal void AcceptPropertyChanges() => _propertyChanged = false;

    internal WorldRevision? Revision => Gate.GetRevision(Document?.World);
    // A floating paste is a preview. Inspection reads the committed world until
    // acceptance starts a real document operation. Keep writes and loads blocked.
    private bool ReadBusy => model.IsRunningTask || Gate.IsBusy;
    internal bool IsBusy => ReadBusy || Document?.Paste != null;

    private void ModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(MainWindowViewModel.SelectedDocument)) Detach();
    }

    private void TilesChanged(int x, int y, int height, int width)
    {
        if (!Gate.IsBusy) Gate.NotifyMutation();
    }

    internal void Detach()
    {
        if (_document == null) return;
        model.PropertyChanged -= ModelChanged;
        _document.TilesChanged -= TilesChanged;
        _tracker?.Dispose();
        _tracker = null;
        _document = null;
    }

    internal OperationRejection TryAcquire(bool mutation, WorldRevision? expected, out Lease? lease, string name)
    {
        Dispatcher.UIThread.VerifyAccess();
        lease = null;
        if (mutation ? IsBusy : ReadBusy) return OperationRejection.Busy;
        if (Document is not { } doc) return OperationRejection.NoWorld;
        if (mutation) doc.ToolSelection.FinishGesture();
        var rejection = Gate.TryAcquire(mutation, expected, out var inner, Language.mcp_running);
        if (inner == null) return rejection;
        _propertyChanged = false;
        lease = new(inner, () =>
        {
            if (_propertyChanged && mutation) doc.MarkModified();
        });
        return OperationRejection.None;
    }

    internal sealed class Lease(WorldOperationCoordinator.Lease inner, Action finish) : IDisposable
    {
        public IDisposable Enter() => inner.Enter();
        public void Dispose()
        {
            try
            {
                using var ownership = inner.Enter();
                finish();
            }
            finally { inner.Dispose(); }
        }
    }
}
