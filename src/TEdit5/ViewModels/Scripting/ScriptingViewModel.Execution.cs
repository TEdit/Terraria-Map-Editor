using TEdit.Editor.Session;
using System;
using System.ComponentModel;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using TEdit.Properties;
using TEdit.Scripting.Engine;
using TEdit.Scripting.Execution;
using TEdit5.Services.Scripting;

namespace TEdit5.ViewModels.Scripting;

public sealed partial class ScriptingViewModel
{
    private DocumentViewModel? _document;
    private bool _loadingWorld;
    private CancellationTokenSource? _run;
    [Reactive] private double _progress;

    public int TimeoutSeconds { get; set; } = 60;
    public string? WorldFolder { get; set; }
    public MainWindowViewModel? Shell { get; set; }

    public DocumentViewModel? Document
    {
        get => _document;
        set
        {
            if (ReferenceEquals(value, _document)) return;
            if (!_loadingWorld) Stop();
            if (_document != null) _document.PropertyChanged -= OnDocumentChanged;
            _document = value;
            if (_document != null) _document.PropertyChanged += OnDocumentChanged;
            this.RaisePropertyChanged(nameof(CanRun));
        }
    }

    private void OnDocumentChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(DocumentViewModel.Operation) or nameof(DocumentViewModel.Paste))
            this.RaisePropertyChanged(nameof(CanRun));
    }

    public bool IsRunning => _run != null;
    public bool CanRun => !IsRunning && Document is { Operation: null, Paste: null };
    public void Stop() => _run?.Cancel();

    private async Task<bool> LoadWorldAsync(string path, CancellationToken cancellation)
    {
        if (Shell is not { } shell) return false;
        // ReplaceDocument temporarily clears the sidebar document. It must not cancel its own script.
        _loadingWorld = true;
        try
        {
            return await shell.LoadWorldCoreAsync(path, unattended: false, cancellation, allowReentry: true) == WorldLoadResult.Loaded;
        }
        finally
        {
            Document = shell.SelectedDocument;
            _loadingWorld = false;
        }
    }

    public async Task RunAsync()
    {
        if (IsRunning) return;
        if (Document is not { } document) { Output = Language.find_no_world_loaded; return; }
        if (!CanRun) { Output = Language.scripting_busy; return; }
        if (string.IsNullOrWhiteSpace(Code)) { Output = Language.scripting_empty; return; }

        document.ToolSelection.FinishGesture();
        var operation = document.TryBeginOperation(Language.history_script);
        if (operation == null) { Output = Language.scripting_busy; return; }
        using var host = new DocumentScriptHost(document, WorldFolder, Shell, operation, LoadWorldAsync);
        using var cancellation = new CancellationTokenSource();
        _run = cancellation;
        this.RaisePropertyChanged(nameof(IsRunning));
        try
        {
            IScriptEngine engine = Engine.Extension == ".lua" ? new LuaScriptEngine() : new JintScriptEngine();
            Output = string.Format(Language.scripting_running, Engine.Name);
            var service = new ScriptExecutionService(host, document.Session.Operations);
            var updates = new ScriptOutput(this);
            var context = new ScriptExecutionContext
            {
                AccessProfile = ScriptAccessProfile.LocalSidebar,
                TimeoutMs = checked(TimeoutSeconds * 1000),
                CancellationToken = cancellation.Token,
                OnLog = updates.Write,
                OnWarn = message => updates.Write(string.Format(Language.scripting_warning, message)),
                OnError = message => updates.Write(string.Format(Language.scripting_error, message)),
                OnProgress = updates.Report,
                OnFindClear = host.ClearResults,
                OnFindResult = host.AddResult,
                OnFindNavigate = host.Navigate
            };
            var run = await service.ExecuteAsync(engine, Code, context, existingLease: operation.Lease);
            updates.Flush();
            Output += Environment.NewLine + (run.Script.Success
                ? string.Format(Language.scripting_done, run.Script.ElapsedMs)
                : string.Format(Language.scripting_elapsed, run.Script.Error, run.Script.ElapsedMs));
        }
        catch (Exception ex) { ReportError(ex); }
        finally
        {
            Progress = 0;
            _run = null;
            this.RaisePropertyChanged(nameof(IsRunning));
            this.RaisePropertyChanged(nameof(CanRun));
        }
    }

    // Coalesce worker output. A loop that logs on every tile must not queue millions of UI operations.
    private sealed class ScriptOutput(ScriptingViewModel owner)
    {
        private const int Limit = 65536;
        private readonly StringBuilder _pending = new();
        private bool _queued;
        private double? _progress;
        private int _remaining = Limit;

        public void Write(string message)
        {
            lock (_pending)
            {
                if (_remaining <= 0) return;
                int count = Math.Min(_remaining, message.Length);
                _pending.AppendLine().Append(message, 0, count);
                _remaining -= count + Environment.NewLine.Length;
                if (_remaining <= 0) _pending.Append('…');
                Schedule();
            }
        }

        public void Report(double value)
        {
            if (!double.IsFinite(value)) return;
            lock (_pending)
            {
                _progress = value;
                Schedule();
            }
        }

        private void Schedule()
        {
            if (_queued) return;
            _queued = true;
            Dispatcher.UIThread.Post(Flush, DispatcherPriority.Background);
        }

        public void Flush()
        {
            string text;
            double? progress;
            lock (_pending)
            {
                if (!_queued) return;
                _queued = false;
                text = _pending.ToString();
                _pending.Clear();
                progress = _progress;
                _progress = null;
            }
            if (progress.HasValue) owner.Progress = progress.Value;
            if (text.Length > 0) owner.Output += text;
        }
    }
}
