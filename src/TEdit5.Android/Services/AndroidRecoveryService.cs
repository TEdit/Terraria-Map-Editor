using System;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Android.Util;
using Avalonia.Threading;
using TEdit.Properties;
using TEdit.Terraria.IO;
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit5.Views;

namespace TEdit5.Android.Services;

/// <summary>
/// Manages Android periodic autosave, OnPause lifecycle autosave into private app storage,
/// and crash/background-kill recovery prompts on next launch without touching user .bak files.
/// </summary>
internal sealed class AndroidRecoveryService
{
    private const string SessionFileName = "recovery_session.json";
    private static readonly TimeSpan PeriodicInterval = TimeSpan.FromMinutes(3);

    private readonly string _sessionPath;
    private readonly SemaphoreSlim _autosaveGate = new(1, 1);
    private WeakReference<MainWindow>? _window;
    private WeakReference<MainWindowViewModel>? _vm;
    private DocumentViewModel? _observedDoc;
    private Func<string?, string?>? _remoteLookup;
    private DispatcherTimer? _timer;
    private bool _recoveryChecked;

    private sealed class RecoverySession
    {
        public string AutosavePath { get; set; } = string.Empty;
        public string? OriginalLocalPath { get; set; }
        public string? OriginalRemotePath { get; set; }
        public string WorldTitle { get; set; } = string.Empty;
        public DateTime SavedUtc { get; set; }
    }

    public AndroidRecoveryService(string appDataDir)
    {
        Directory.CreateDirectory(appDataDir);
        _sessionPath = Path.Combine(appDataDir, SessionFileName);
    }

    public void Attach(MainWindow window, MainWindowViewModel vm, Func<string?, string?> remoteLookup)
    {
        _window = new WeakReference<MainWindow>(window);
        _vm = new WeakReference<MainWindowViewModel>(vm);
        _remoteLookup = remoteLookup;

        vm.PropertyChanged += OnViewModelPropertyChanged;
        ObserveDocument(vm.SelectedDocument);

        _timer?.Stop();
        _timer = new DispatcherTimer { Interval = PeriodicInterval };
        _timer.Tick += async (_, _) => await TryAutosaveAsync("periodic");

        window.AttachedToVisualTree += (_, _) =>
        {
            _timer?.Start();
            if (!_recoveryChecked)
            {
                _recoveryChecked = true;
                Dispatcher.UIThread.Post(async () => await PromptRecoveryIfAvailableAsync(window, vm),
                    DispatcherPriority.Background);
            }
        };

        window.DetachedFromVisualTree += (_, _) =>
        {
            _timer?.Stop();
            vm.PropertyChanged -= OnViewModelPropertyChanged;
            ObserveDocument(null);
        };
    }

    public void OnAppPaused()
    {
        if (Dispatcher.UIThread.CheckAccess())
            _ = TryAutosaveAsync("onPause");
        else
            Dispatcher.UIThread.Post(() => _ = TryAutosaveAsync("onPause"));
    }

    public void ClearSession()
    {
        try
        {
            if (File.Exists(_sessionPath))
                File.Delete(_sessionPath);
        }
        catch (Exception ex)
        {
            Log.Warn("TEditRecovery", $"Failed to clear recovery session: {ex.Message}");
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainWindowViewModel.SelectedDocument) &&
            _vm?.TryGetTarget(out var vm) == true)
        {
            ObserveDocument(vm.SelectedDocument);
        }
    }

    private void ObserveDocument(DocumentViewModel? doc)
    {
        if (ReferenceEquals(_observedDoc, doc)) return;
        if (_observedDoc != null)
            _observedDoc.Saved -= ClearSession;
        _observedDoc = doc;
        if (_observedDoc != null)
            _observedDoc.Saved += ClearSession;
    }

    private async Task TryAutosaveAsync(string reason)
    {
        if (_vm?.TryGetTarget(out var vm) != true || vm == null) return;
        if (!vm.Preferences.Autosave || !vm.IsIdle || vm.SelectedDocument is not { NeedsAutosave: true, Paste: null } doc)
            return;

        if (!await _autosaveGate.WaitAsync(0))
            return;

        try
        {
            if (!vm.Preferences.Autosave || !vm.IsIdle || !ReferenceEquals(vm.SelectedDocument, doc) ||
                !doc.NeedsAutosave || doc.Paste != null)
                return;

            string expectedPath = ResolveAutosavePath(doc);
            DateTime? prevWriteUtc = File.Exists(expectedPath) ? File.GetLastWriteTimeUtc(expectedPath) : null;
            await vm.AutosaveAsync();

            // Confirm autosave actually completed and updated the file rather than returning early.
            if (!doc.NeedsAutosave && File.Exists(expectedPath))
            {
                var info = new FileInfo(expectedPath);
                if (info.Length > 0 && (prevWriteUtc == null || info.LastWriteTimeUtc >= prevWriteUtc.Value))
                {
                    SaveSession(new RecoverySession
                    {
                        AutosavePath = expectedPath,
                        OriginalLocalPath = doc.FilePath,
                        OriginalRemotePath = _remoteLookup?.Invoke(doc.FilePath),
                        WorldTitle = string.IsNullOrWhiteSpace(doc.World.Title)
                            ? Path.GetFileNameWithoutExtension(expectedPath)
                            : doc.World.Title,
                        SavedUtc = DateTime.UtcNow
                    });
                    Log.Info("TEditRecovery", $"Autosaved ({reason}) -> {Path.GetFileName(expectedPath)}");
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn("TEditRecovery", $"Autosave ({reason}) failed: {ex.Message}");
        }
        finally
        {
            _autosaveGate.Release();
        }
    }

    private async Task PromptRecoveryIfAvailableAsync(MainWindow window, MainWindowViewModel vm)
    {
        var session = LoadSession();
        if (session == null) return;

        if (string.IsNullOrWhiteSpace(session.AutosavePath) || !File.Exists(session.AutosavePath))
        {
            ClearSession();
            return;
        }

        var autosaveInfo = new FileInfo(session.AutosavePath);
        if (autosaveInfo.Length <= 0)
        {
            ClearSession();
            return;
        }

        // Skip if the original world file was already saved after the autosave snapshot.
        if (!string.IsNullOrEmpty(session.OriginalLocalPath) && File.Exists(session.OriginalLocalPath))
        {
            var origWriteUtc = File.GetLastWriteTimeUtc(session.OriginalLocalPath);
            if (origWriteUtc > session.SavedUtc.AddSeconds(2))
            {
                ClearSession();
                return;
            }
        }

        // Check eligibility BEFORE clearing recovery manifest so a busy startup never discards it.
        if (!vm.IsIdle || vm.HasWorld) return;

        // Clear manifest only right as we present the prompt so a cancelled/failed recovery never loops.
        ClearSession();

        string timestamp = session.SavedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
        string title = string.IsNullOrWhiteSpace(session.WorldTitle)
            ? Path.GetFileNameWithoutExtension(session.AutosavePath)
            : session.WorldTitle;
        string body = $"{title} ({timestamp})\n\n{Language.dialog_unsaved_content}";

        int choice = await DialogService.ShowAsync(
            window,
            Language.backup_type_autosave,
            body,
            Language.world_explorer_open,
            Language.common_cancel);

        if (choice != 0) return;

        try
        {
            await window.OpenPathAsync(session.AutosavePath);
            if (vm.SelectedDocument is { } recovered)
            {
                // Keep autosave isolated so Save forces Save As and never overwrites .bak or .autosave.
                recovered.OriginalBackupPath = session.AutosavePath;
                recovered.MarkModified();
            }
        }
        catch (Exception ex)
        {
            Log.Warn("TEditRecovery", $"Failed to recover autosave: {ex.Message}");
        }
    }

    private static string ResolveAutosavePath(DocumentViewModel doc)
    {
        string name = Path.GetFileNameWithoutExtension(doc.FilePath) ?? $"newworld-{doc.World.WorldId}";
        string path = Path.Combine(DocumentService.AutosaveDirectory, name + ".autosave");
        if (WorldFiles.SamePath(doc.OriginalBackupPath, path))
            path = Path.Combine(DocumentService.AutosaveDirectory, name + ".recovered.autosave");
        return path;
    }

    private void SaveSession(RecoverySession session)
    {
        try
        {
            string tmp = _sessionPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(session));
            File.Move(tmp, _sessionPath, overwrite: true);
        }
        catch (Exception ex)
        {
            Log.Warn("TEditRecovery", $"Failed to write recovery manifest: {ex.Message}");
        }
    }

    private RecoverySession? LoadSession()
    {
        try
        {
            if (!File.Exists(_sessionPath)) return null;
            return JsonSerializer.Deserialize<RecoverySession>(File.ReadAllText(_sessionPath));
        }
        catch
        {
            ClearSession();
            return null;
        }
    }
}
