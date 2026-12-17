using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using TEdit.Editor;
using TEdit.Editor.Undo;
using TEdit.Properties;
using TEdit.Scripting.Api;
using TEdit.Scripting.Engine;
using TEdit.Scripting.Execution;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Inspect;

namespace TEdit5.Services.Scripting;

/// <summary>Owns the current document operation until finalization or an explicit tools.load handoff.</summary>
internal sealed class DocumentScriptHost(DocumentViewModel document, string? folder, MainWindowViewModel? shell,
    IDisposable operation, Func<string, CancellationToken, Task<bool>> load) : IScriptExecutionHost, IDisposable
{
    internal DocumentViewModel Document { get; private set; } = document;
    private IDisposable _operation = operation;
    private ScriptApi _api = null!;
    private ScriptExecutionContext _context = null!;
    private readonly Selection _selection = new();
    private SelectionHistoryState _before;
    private WorldChangeTracker? _tracker;
    private bool _propertiesChanged;
    private SearchResults _previous = null!;
    private List<WorldMatch>? _results;
    private int? _navigate;

    public object CurrentWorld => Document.World;

    public async Task InvokeAsync(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess()) action();
        else await Dispatcher.UIThread.InvokeAsync(action);
    }

    public ScriptApi CreateApi(ScriptExecutionContext context)
    {
        _context = context;
        CaptureDocument();
        _api = new ScriptApi(Document.World, Document.UndoManager, _selection, context,
            sheets: Document.Inspection.GetSprites(Document).AllSheets);
        if (context.AccessProfile == ScriptAccessProfile.LocalSidebar)
            _api.Tools = new ToolsApi(this, _selection, folder, context.CancellationToken, shell?.Preferences.SteamWorldsPath);
        return _api;
    }

    private void CaptureDocument()
    {
        Dispatcher.UIThread.VerifyAccess();
        _tracker?.Dispose();
        _tracker = new WorldChangeTracker(Document.World, () => _propertiesChanged = true);
        _before = SelectionHistoryState.Capture(Document.Selection);
        _before.Apply(_selection);
        _previous = Document.Inspection.Results;
        _results = null;
        _navigate = null;
        _propertiesChanged = false;
    }

    // Without a version, the world keeps its own format.
    internal async Task<bool> SaveAsync(string path, int? version = null)
    {
        if (shell == null || shell.SelectedDocument != Document) return false;
        try
        {
            _context.CancellationToken.ThrowIfCancellationRequested();
            if (File.Exists(path) || File.Exists(DocumentService.SidecarPath(path)))
            {
                var prompt = string.Format(Language.ResourceManager.GetString("scripting_overwrite_world", Language.Culture)!, path);
                if (shell.ConfirmScript == null || !await shell.ConfirmScript(Language.dialog_world_modified_title, prompt))
                    return false;
            }
            await CommitEditsAsync();
            _context.CancellationToken.ThrowIfCancellationRequested();
            if (shell.SelectedDocument != Document) return false;
            var target = version is { } chosen
                ? new SaveTarget(chosen > 0 ? chosen : (int)Document.World.Version, PreserveAll: true) : null;
            await shell.RunAsync(progress => shell.DocumentService.SaveAsync(Document, path, progress, target));
            // Saving updates revision and timestamps. Subsequent script edits start a new dirty interval.
            _propertiesChanged = false;
            return true;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception error)
        {
            Trace.TraceWarning(error.ToString());
            _context.OnError?.Invoke(error.Message);
            return false;
        }
    }

    internal async Task<bool> LoadAsync(string path)
    {
        if (!_api.CanLoad || shell == null || shell.SelectedDocument != Document || !File.Exists(path)) return false;
        _context.CancellationToken.ThrowIfCancellationRequested();
        await CommitEditsAsync();
        if (Document.IsModified && (shell.ConfirmScript == null ||
            !await shell.ConfirmScript(Language.dialog_unsaved_title, Language.dialog_reload_world_prompt))) return false;
        _context.CancellationToken.ThrowIfCancellationRequested();
        if (shell.SelectedDocument != Document) return false;

        // Enter the shell's busy state immediately after releasing the old document.
        // No UI work may interleave before the validated load starts.
        _operation.Dispose();
        try
        {
            if (shell.ConfirmRecordingAsync != null && !await shell.ConfirmRecordingAsync()) return false;
            return await load(path, _context.CancellationToken);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception error)
        {
            Trace.TraceWarning(error.ToString());
            _context.OnError?.Invoke(error.Message);
            return false;
        }
        finally
        {
            var next = shell.SelectedDocument ?? throw new OperationCanceledException();
            _operation = next.TryBeginOperation(Language.history_script) ?? throw new OperationCanceledException();
            if (Document != next)
            {
                Document = next;
                CaptureDocument();
                _api.BindWorld(next.World, next.UndoManager, _selection, _context, next.Inspection.GetSprites(next).AllSheets);
            }
        }
    }

    public void ClearResults()
    {
        _results = [];
        _navigate = null;
    }

    public void AddResult(string name, int x, int y, string kind, string? extra)
    {
        _results ??= [.. _previous.Rows];
        _results.Add(new(string.IsNullOrEmpty(extra) ? name : $"{name} · {extra}", kind, x, y, null));
    }

    public void Navigate(int index) => _navigate = index;

    public Task FinalizeExecutionAsync(ScriptApi api) => CommitEditsAsync();

    private async Task CommitEditsAsync()
    {
        var world = Document.World;
        var undo = Document.UndoManager;
        int initialIndex = undo.CurrentIndex;
        await undo.SaveUndoAsync(Language.history_script);
        if (_propertiesChanged) Document.MarkModified();
        if (_propertiesChanged || undo.CurrentIndex != initialIndex)
            Document.NotifyRegion(0, 0, world.TilesHigh, world.TilesWide);

        _propertiesChanged = false;
        var area = _selection.SelectionArea;
        if (_selection.IsActive && (area.X < 0 || area.Y < 0 || area.Width <= 0 || area.Height <= 0 ||
            area.Width > world.TilesWide - area.X || area.Height > world.TilesHigh - area.Y))
            _before.Apply(_selection);
        SelectionHistoryState.Capture(_selection).Apply(Document.Selection);
        undo.RecordSelectionChange(Document.Selection, _before, TimeSpan.Zero);
        _before = SelectionHistoryState.Capture(Document.Selection);

        var state = Document.Inspection;
        if (_results != null)
        {
            state.Results = new(_results, _results.Count);
            state.CurrentResult = null;
        }
        if (_navigate is int index && (uint)index < state.Results.Rows.Count)
        {
            var row = state.CurrentResult = state.Results.Rows[index];
            if (world.ValidTileLocation(row.X, row.Y)) Document.RequestFocus(row.X, row.Y);
        }
        _previous = state.Results;
        _results = null;
        _navigate = null;
    }

    public void Dispose()
    {
        _tracker?.Dispose();
        _operation.Dispose();
    }
}
