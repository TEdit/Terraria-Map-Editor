using TEdit.Editor.Edits;
using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using TEdit.Editor.Plugins;
using TEdit.Geometry;
using TEdit.Properties;
using TEdit5.Services;
using TEdit5.Services.Plugins;
using TEdit5.ViewModels;

namespace TEdit5.Views.Plugins;

internal abstract class ReplayWindow : Window
{
    protected readonly MainWindowViewModel Model;
    protected readonly DocumentViewModel Document;
    protected readonly DispatcherTimer Timer = new();
    protected readonly TextBlock PositionLabel = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0) };
    protected readonly WrapPanel Controls = new() { VerticalAlignment = VerticalAlignment.Center };
    protected bool Active => Model.CanEdit && Model.SelectedDocument == Document && Document.Paste == null;
    protected static string ReplayText(string key) => Language.ResourceManager.GetString(key, Language.Culture)!;

    protected ReplayWindow(MainWindowViewModel model, DocumentViewModel document, string title, double width)
    {
        Model = model;
        Document = document;
        Title = title;
        Topmost = true;
        Width = width; MinWidth = 280; SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        model.PropertyChanged += SessionChanged;
        Closed += (_, _) => { Timer.Stop(); model.PropertyChanged -= SessionChanged; };
    }

    private void SessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Model.SelectedDocument) && Model.SelectedDocument != Document) Close();
    }

    protected static void SetIcon(Button button, string path, string title, bool highlight = false)
    {
        button.Content = new PathIcon { Width = 15, Height = 15, Data = Geometry.Parse(path) };
        if (highlight) button.Foreground = Brushes.IndianRed;
        else button.ClearValue(ForegroundProperty);
        AutomationProperties.SetName(button, title);
        ToolTip.SetTip(button, title);
    }

    protected Button AddButton(string geometry, string title, Func<Task> action)
    {
        var button = new Button { Margin = new Thickness(3), Padding = new Thickness(10, 6) };
        SetIcon(button, geometry, title);
        button.Click += async (_, _) =>
        {
            if (!Active) return;
            try { await action(); }
            catch (Exception ex) { if (IsVisible) await DialogService.MessageAsync(this, Title!, ex.Message); }
        };
        Controls.Children.Add(button);
        return button;
    }
}

internal sealed class ReplayRecorderWindow : ReplayWindow
{
    private const string Record = "M 0,8 A 8,8 0 1 1 16,8 A 8,8 0 1 1 0,8 Z";
    private static FilePickerFileType ReplayType => new(Language.plugin_replay_title) { Patterns = ["*.TEditReplay"] };
    private readonly Func<Task<bool>> _canReplace;
    private readonly Button _record, _open;
    private ReplayCapture? _capture;
    private bool _confirming;
    internal bool HasRecording => _capture != null;

    public ReplayRecorderWindow(MainWindowViewModel model, DocumentViewModel doc, Func<Task<bool>> canReplace)
        : base(model, doc, Language.plugin_replay_recorder_title, 340)
    {
        _canReplace = canReplace;
        _record = AddButton(Record, ReplayText("plugin_replay_record"), ToggleAsync);
        _open = AddButton("M0,2 H6 L8,4 H16 V6 H3 L0,14 Z M4,7 H18 L15,15 H1 Z", Language.menu_file_open, OpenAsync);
        Controls.Children.Add(PositionLabel);
        Controls.Margin = new Thickness(10);
        Content = Controls;
        Timer.Interval = TimeSpan.FromMilliseconds(100);
        Timer.Tick += (_, _) => UpdatePosition();
        Closing += ConfirmClose;
        Closed += (_, _) => _capture?.Dispose();
        UpdatePosition();
    }

    private void UpdatePosition() =>
        PositionLabel.Text = $"{_capture?.Elapsed ?? TimeSpan.Zero:hh\\:mm\\:ss}   •   {_capture?.Count ?? 0:N0}";

    private async void ConfirmClose(object? sender, WindowClosingEventArgs args)
    {
        if (!HasRecording) return;
        args.Cancel = true;
        // Leave the Closing event before showing the owned confirmation or closing again.
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        if (IsVisible && await ConfirmStopAsync() && IsVisible) Close();
    }

    internal async Task<bool> ConfirmStopAsync()
    {
        if (_capture == null) return true;
        if (_confirming) return false;
        bool detached = Model.SelectedDocument != Document;
        if (!detached) Document.ToolSelection.FinishGesture();
        using var operation = Document.TryBeginOperation(Title!, allowReentry: true);
        if (operation == null) return false;
        _confirming = true;
        try
        {
            // Non-interactive replacements can bypass the normal world switch prompt.
            if (detached)
            {
                await SaveRecordingAsync(null);
                return true;
            }
            var choice = await DialogService.ShowAsync(this, Title!, ReplayText("plugin_replay_unsaved"),
                Language.common_save, Language.dialog_dont_save, Language.common_cancel);
            if (choice == 1) DiscardRecording();
            else if (choice == 0)
            {
                var path = await ChoosePathAsync();
                if (path == null) return false;
                await SaveRecordingAsync(path);
            }
            else return false;
            return true;
        }
        catch (Exception ex)
        {
            if (IsVisible) await DialogService.MessageAsync(this, Title!, ex.Message);
            return false;
        }
        finally { _confirming = false; }
    }

    internal async Task ToggleAsync()
    {
        if (!Active) return;
        Document.ToolSelection.FinishGesture();
        if (_capture == null)
        {
            _capture = new ReplayCapture(Document.UndoManager, Document.World);
            _open.IsEnabled = false;
            SetIcon(_record, "M0,0 H16 V16 H0 Z", Language.scripting_stop, true);
            Timer.Start();
            return;
        }

        using var operation = Document.TryBeginOperation(Title!);
        if (operation == null) return;
        await SaveRecordingAsync(await ChoosePathAsync());
    }

    private async Task<string?> ChoosePathAsync()
    {
        var target = await StorageProvider.SaveFilePickerAsync(new()
        {
            Title = Title, SuggestedFileName = _capture!.Name, DefaultExtension = "TEditReplay",
            ShowOverwritePrompt = true, FileTypeChoices = [ReplayType]
        });
        return target?.TryGetLocalPath();
    }

    internal async Task SaveRecordingAsync(string? path)
    {
        var recording = await _capture!.SnapshotAsync();
        var target = path ?? Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.TEditReplay");
        ReplayCapture.Save(recording, target);
        DiscardRecording();
        if (path == null && IsVisible)
            await DialogService.MessageAsync(this, Title!, string.Format(ReplayText("plugin_replay_saved"), target));
    }

    private void DiscardRecording()
    {
        Timer.Stop();
        _capture?.Dispose();
        _capture = null;
        _open.IsEnabled = true;
        SetIcon(_record, Record, ReplayText("plugin_replay_record"));
        UpdatePosition();
    }

    private async Task OpenAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new() { Title = Title, FileTypeFilter = [ReplayType] });
        if (files.FirstOrDefault()?.TryGetLocalPath() is not { } path || !Active) return;
        try
        {
            var owner = (Window)Owner!;
            Controls.IsEnabled = false;
            var (world, player, regions) = await Task.Run(() => ReplayCapture.Open(path));
            if (!IsVisible || !Active || !await _canReplace() || !Active) return;
            var doc = new DocumentViewModel(world, Model.ToolSelection, Model.ToolSelection.TilePicker);
            Model.ReplaceDocument(doc);
            new ReplayPlayerWindow(Model, doc, player, regions).Show(owner);
        }
        catch (Exception ex)
        {
            if (IsVisible) await DialogService.MessageAsync(this, Title!, string.Format(Language.plugin_replay_open_failed, ex.Message));
        }
        finally { Controls.IsEnabled = true; }
    }
}

internal sealed class ReplayPlayerWindow : ReplayWindow
{
    private static readonly double[] Speeds = [.5, 1, 2, 4, 16];
    private static readonly int[] Delays = [10, 50, 100, 250, 500, 1000];
    private const string Play = "M0,0 L14,8 L0,16 Z";
    private readonly ReplayPlayer _player;
    private readonly RectangleInt32[] _regions;
    private readonly Button _toggle;
    private readonly ComboBox _mode = new() { ItemsSource = new[] { Language.plugin_replay_speed, Language.plugin_replay_delay },
        SelectedIndex = 0, MinWidth = 100, Margin = new Thickness(3) };
    private readonly ComboBox _rate = new() { MinWidth = 90, Margin = new Thickness(3) };
    private readonly Slider _progress = new() { Minimum = 0, VerticalAlignment = VerticalAlignment.Center };
    private bool _updating;
    private bool TimeMode => _mode.SelectedIndex == 0;

    public ReplayPlayerWindow(MainWindowViewModel model, DocumentViewModel doc, ReplayPlayer player, RectangleInt32[] regions)
        : base(model, doc, Language.plugin_replay_player_title, 620)
    {
        _player = player;
        _regions = regions;
        AddButton("M0,0 H3 V16 H0 Z M16,0 L4,8 L16,16 Z", Language.history_start, () => Change(() => _player.Seek(0)));
        AddButton("M14,0 L0,8 L14,16 Z", ReplayText("plugin_replay_back"), () => Change(_player.StepBackward));
        _toggle = AddButton(Play, ReplayText("plugin_replay_play"), () => Change(() =>
        {
            if (_player.IsPlaying) _player.Pause();
            else
            {
                if (_player.CurrentIndex == _player.FrameCount) _player.Seek(0);
                _player.Play();
                Timer.Start();
            }
        }));
        AddButton("M0,0 L14,8 L0,16 Z M15,0 H18 V16 H15 Z", ReplayText("plugin_replay_forward"), () => Change(_player.StepForward));
        Controls.Children.Add(_mode);
        Controls.Children.Add(_rate);
        Controls.Children.Add(PositionLabel);
        _mode.SelectionChanged += (_, _) => ConfigureMode();
        _rate.SelectionChanged += (_, _) =>
        {
            if (_rate.SelectedIndex < 0) return;
            if (TimeMode) _player.SetSpeed(Speeds[_rate.SelectedIndex]);
            else _player.SetDelay(Delays[_rate.SelectedIndex]);
        };
        _progress.ValueChanged += (_, _) =>
        {
            if (_updating) return;
            Change(() =>
            {
                if (TimeMode) _player.SeekByTime(_progress.Value);
                else _player.Seek((int)Math.Round(_progress.Value));
            });
        };
        Timer.Interval = TimeSpan.FromMilliseconds(10);
        Timer.Tick += (_, _) =>
        {
            if (!Active) { _player.Pause(); UpdateDisplay(); }
            else Change(_player.OnTick);
        };
        Content = new StackPanel { Margin = new Thickness(10), Spacing = 4, Children = { Controls, _progress } };
        ConfigureMode();
    }

    private void ConfigureMode()
    {
        _player.SetMode(TimeMode ? PlaybackMode.Speed : PlaybackMode.Delay);
        _rate.ItemsSource = TimeMode ? Speeds.Select(x => $"{x}×").ToArray() : Delays.Select(x => $"{x} ms").ToArray();
        _rate.SelectedIndex = TimeMode ? 1 : 2;
        UpdateDisplay();
    }

    private Task Change(Action action)
    {
        if (!Active) return Task.CompletedTask;
        using var operation = Document.TryBeginOperation(Title!);
        if (operation == null) return Task.CompletedTask;
        int previous = _player.CurrentIndex;
        action();
        if (previous != _player.CurrentIndex)
        {
            for (int i = Math.Min(previous, _player.CurrentIndex); i < Math.Max(previous, _player.CurrentIndex); i++)
            {
                var area = _regions[i];
                if (!area.IsEmpty) Document.NotifyRegion(area.X, area.Y, area.Height, area.Width);
            }
            Document.MarkModified();
        }
        UpdateDisplay();
        return Task.CompletedTask;
    }

    private void UpdateDisplay()
    {
        if (!_player.IsPlaying) Timer.Stop();
        if (_updating) return;
        _updating = true;
        try
        {
            bool playing = _player.IsPlaying;
            if (_toggle.Tag is not bool state || state != playing)
            {
                _toggle.Tag = playing;
                SetIcon(_toggle, playing ? "M0,0 H5 V16 H0 Z M10,0 H15 V16 H10 Z" : Play,
                    ReplayText(playing ? "plugin_replay_pause" : "plugin_replay_play"), playing);
            }
            _progress.Maximum = TimeMode ? _player.TotalTime : _player.FrameCount;
            _progress.Value = TimeMode ? _player.CurrentTime : _player.CurrentIndex;
            PositionLabel.Text = TimeMode
                ? $"{TimeSpan.FromMilliseconds(_player.CurrentTime):hh\\:mm\\:ss} / {TimeSpan.FromMilliseconds(_player.TotalTime):hh\\:mm\\:ss}"
                : $"{_player.CurrentIndex} / {_player.FrameCount}";
        }
        finally { _updating = false; }
    }
}
