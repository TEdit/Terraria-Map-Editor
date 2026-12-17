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
internal sealed class McpEditor(MainWindowViewModel model)
{
    internal MainWindowViewModel Model => model;
    internal DocumentOperations WorldOperations { get; } = new(model);
    internal World CurrentWorld => WorldOperations.Document!.World;
    internal Selection Selection => WorldOperations.Document!.Selection;
    internal UndoManager UndoManager => WorldOperations.Document!.UndoManager;

    internal System.Collections.Generic.IReadOnlyList<SpriteSheet> SpriteSheets
    {
        get
        {
            Dispatcher.UIThread.VerifyAccess();
            var doc = WorldOperations.Document!;
            return doc.Inspection.GetSprites(doc).AllSheets;
        }
    }

    internal async Task FinalizeScriptExecutionAsync(string label)
    {
        var document = WorldOperations.Document!;
        await document.UndoManager.SaveUndoAsync(label);
        document.NotifyRegion(0, 0, document.World.TilesHigh, document.World.TilesWide);
    }

    internal async Task<string?> SaveUnattendedAsync()
    {
        var document = WorldOperations.Document!;
        if (document.OriginalBackupPath != null || document.FilePath is not { } path ||
            !Path.GetExtension(path).Equals(".wld", StringComparison.OrdinalIgnoreCase) ||
            !WorldFileState.IsTracked(document.World, path)) return "save_path_required";
        if (DocumentService.ExternalChange(document, path) != null) return "file_changed";
        try { await model.RunAsync(progress => model.DocumentService.SaveAsync(document, path, progress)); }
        catch (WorldFileChangedException) { return "file_changed"; }
        // The new timestamp and file revision are already saved.
        WorldOperations.AcceptPropertyChanges();
        return null;
    }

    internal Task<int> ReplayHistoryAsync(int position)
    {
        int changed = WorldOperations.Document!.ReplayHistory(position);
        // History tracks these changes, so undoing to the saved step must leave the world unmodified.
        WorldOperations.AcceptPropertyChanges();
        return Task.FromResult(changed);
    }

    internal void Detach() => WorldOperations.Detach();
}

internal sealed class DocumentOperations(MainWindowViewModel model)
{
    private readonly WorldOperationCoordinator _gate = new();
    private DocumentViewModel? _document;
    private WorldChangeTracker? _tracker;
    private bool _propertyChanged;
    internal CancellationToken ActiveCancellation => _gate.ActiveCancellation;

    internal DocumentViewModel? Document
    {
        get
        {
            if (_gate.IsBusy || ReferenceEquals(model.SelectedDocument, _document)) return _document;
            Detach();
            if (model.SelectedDocument is { } doc)
            {
                _document = doc;
                model.PropertyChanged += ModelChanged;
                _gate.TrySetWorld(doc.World);
                doc.TilesChanged += TilesChanged;
                doc.Selection.PropertyChanged += SelectionChanged;
                _tracker = new WorldChangeTracker(doc.World, () =>
                {
                    if (_gate.IsBusy) _propertyChanged = true;
                    else _gate.NotifyMutation();
                });
            }
            return _document;
        }
    }

    internal void AcceptPropertyChanges() => _propertyChanged = false;

    internal WorldRevision? Revision => _gate.GetRevision(Document?.World);
    // A floating paste is a preview. Inspection reads the committed world until
    // acceptance starts a real document operation. Keep writes and loads blocked.
    private bool ReadBusy => !model.IsIdle || _gate.IsBusy;
    internal bool IsBusy => ReadBusy || Document?.Paste != null;

    private void ModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(MainWindowViewModel.SelectedDocument) && !_gate.IsBusy) Detach();
    }

    private void SelectionChanged(object? sender, PropertyChangedEventArgs args) => _gate.NotifyMutation();
    private void TilesChanged(int x, int y, int height, int width)
    {
        if (!_gate.IsBusy) _gate.NotifyMutation();
    }

    internal void Detach()
    {
        if (_document == null) return;
        model.PropertyChanged -= ModelChanged;
        _document.TilesChanged -= TilesChanged;
        _document.Selection.PropertyChanged -= SelectionChanged;
        _tracker?.Dispose();
        _tracker = null;
        _document = null;
        _gate.TrySetWorld(null);
    }

    internal OperationRejection TryAcquire(bool mutation, WorldRevision? expected, out Lease? lease, string name)
    {
        Dispatcher.UIThread.VerifyAccess();
        lease = null;
        if (mutation ? IsBusy : ReadBusy) return OperationRejection.Busy;
        if (Document is not { } doc) return OperationRejection.NoWorld;
        if (mutation) doc.ToolSelection.FinishGesture();
        var rejection = _gate.TryAcquire(mutation, expected, out var inner, name);
        if (inner == null) return rejection;
        try
        {
            _propertyChanged = false;
            IDisposable? operation = null;
            if (mutation)
            {
                operation = doc.TryBeginOperation(Language.mcp_running);
                if (operation == null) return OperationRejection.Busy;
            }
            lease = new(inner, operation, () =>
            {
                if (_propertyChanged && mutation) doc.MarkModified();
            });
            return OperationRejection.None;
        }
        finally { if (lease == null) inner.Dispose(); }
    }

    internal sealed class Lease(WorldOperationCoordinator.Lease inner, IDisposable? operation, Action finish) : IDisposable
    {
        public IDisposable Enter() => inner.Enter();
        public void Dispose()
        {
            try { finish(); }
            finally { inner.Dispose(); operation?.Dispose(); }
        }
    }
}
