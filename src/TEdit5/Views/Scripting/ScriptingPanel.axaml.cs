using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using TEdit.Properties;
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Scripting;

namespace TEdit5.Views.Scripting;

public partial class ScriptingPanel : UserControl, IScriptPanel
{
    private readonly ScriptingViewModel _model = new();
    private bool _busy;
    public bool IsModified => _model.IsModified;
    public MainWindowViewModel? Shell { get => _model.Shell; set => _model.Shell = value; }
    public DocumentViewModel? Document { get => _model.Document; set => _model.Document = value; }
    public int TimeoutSeconds { get => _model.TimeoutSeconds; set => _model.TimeoutSeconds = value; }
    public string? WorldFolder { get => _model.WorldFolder; set => _model.WorldFolder = value; }
    public bool IsRunning => _model.IsRunning;
    public void Stop() => _model.Stop();

    public ScriptingPanel()
    {
        InitializeComponent();
        DataContext = _model;
        ConnectLineNumbers();
        CodeEditor.AddHandler(KeyDownEvent, CompletionKeyDown, RoutingStrategies.Tunnel);
        CodeEditor.AddHandler(TextInputEvent, CompletionTextEntered, RoutingStrategies.Bubble, handledEventsToo: true);
        CodeEditor.PointerPressed += (_, _) => Completions.IsVisible = false;
        Workspace.SizeChanged += (_, e) =>
        {
            var rows = Workspace.RowDefinitions;
            rows[2].MaxHeight = Math.Max(rows[2].MinHeight,
                e.NewSize.Height - rows[0].MinHeight - rows[1].Height.Value - 2 * Workspace.RowSpacing);
        };
        EditorArea.SizeChanged += (_, _) => ArrangeReference();
        _model.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(_model.ShowApi)) ArrangeReference();
            if (args.PropertyName is nameof(_model.Engine) or nameof(_model.FileName) or nameof(_model.IsRunning))
                Completions.IsVisible = false;
        };
        OutputLog.TextChanged += (_, _) => OutputLog.CaretIndex = OutputLog.Text?.Length ?? 0;
    }

    private void ArrangeReference()
    {
        // Keep the WPF editor / API / output order unless the splitter leaves too little
        // height for two readable panes. Then share the available width above the splitter.
        var height = EditorArea.Bounds.Height;
        bool beside = _model.ShowApi && height < 156;
        double below = _model.ShowApi && !beside ? Math.Min(250, Math.Floor(height / 2)) : 0;
        EditorArea.ColumnDefinitions[2].Width = beside ? new GridLength(0.85, GridUnitType.Star) : new GridLength(0);
        EditorArea.RowDefinitions[2].Height = new GridLength(below);
        Grid.SetRow(ApiReference, beside ? 0 : 2);
        Grid.SetColumn(ApiReference, beside ? 2 : 0);
        Grid.SetColumnSpan(ApiReference, beside ? 1 : 2);
        Grid.SetRowSpan(ApiReference, beside ? 2 : 1);
        ApiReference.Margin = beside ? new Thickness(4, 0, 0, 0) : new Thickness(0, 4, 0, 0);
        Completions.MaxHeight = Math.Clamp(height - below - 28, 24, 116);
    }

    private void CompletionTextEntered(object? sender, TextInputEventArgs args)
    {
        if (args.Text == "." || Completions.IsVisible && args.Text?.All(char.IsLetterOrDigit) == true)
            Suggest();
        else Completions.IsVisible = false;
    }

    private int _wordStart;

    private void Suggest()
    {
        var choices = ScriptCompletion.Suggest(CodeEditor.Text ?? "", CodeEditor.CaretIndex, out _wordStart);
        Completions.ItemsSource = choices;
        Completions.SelectedIndex = choices.Length > 0 ? 0 : -1;
        Completions.IsVisible = choices.Length > 0;
    }

    private void CompletionKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key == Key.Space && args.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta)
        {
            Suggest();
            args.Handled = true;
            return;
        }
        if (!Completions.IsVisible) return;
        switch (args.Key)
        {
            case Key.Up or Key.Down:
                Completions.SelectedIndex = Math.Clamp(Completions.SelectedIndex + (args.Key == Key.Up ? -1 : 1),
                    0, Completions.ItemCount - 1);
                Completions.ScrollIntoView(Completions.SelectedIndex);
                break;
            case Key.Tab or Key.Enter:
                Complete();
                break;
            case Key.Escape:
                Completions.IsVisible = false;
                break;
            case Key.Left or Key.Right or Key.Home or Key.End or Key.Back or Key.Delete:
                Completions.IsVisible = false;
                return;
            default: return;
        }
        args.Handled = true;
    }

    private void CompleteDoubleTapped(object? sender, TappedEventArgs args) => Complete();

    private void Complete()
    {
        Completions.IsVisible = false;
        if (Completions.SelectedItem is not ScriptCompletion item || _wordStart > CodeEditor.CaretIndex) return;
        int end = CodeEditor.CaretIndex;
        CodeEditor.SelectionStart = _wordStart;
        CodeEditor.SelectionEnd = end;
        CodeEditor.SelectedText = item.Name;
        CodeEditor.CaretIndex = _wordStart + item.Name.Length;
        CodeEditor.Focus();
    }

    private async void RunClicked(object? sender, RoutedEventArgs e)
    {
        if (!_busy) await _model.RunAsync();
    }

    private void StopClicked(object? sender, RoutedEventArgs e) => Stop();

    private void ConnectLineNumbers()
    {
        double scrollY = 0;
        var offset = new TranslateTransform();
        LineNumbers.RenderTransform = offset;
        int lines = 1;
        void Update()
        {
            double height = CodeEditor.LineHeight;
            int first = (int)(scrollY / height);
            int visible = Math.Max(0, Math.Min(lines - first, (int)(CodeEditor.Bounds.Height / height) + 2));
            LineNumbers.Text = string.Join(Environment.NewLine, Enumerable.Range(first + 1, visible));
            offset.Y = first * height - scrollY;
        }
        void CountLines()
        {
            lines = 1 + CodeEditor.Text.AsSpan().Count('\n');
            Update();
        }
        CodeEditor.AddHandler(ScrollViewer.ScrollChangedEvent, (_, args) =>
        {
            if (args.Source is ScrollViewer viewer) scrollY = viewer.Offset.Y;
            Update();
        }, handledEventsToo: true);
        CodeEditor.SizeChanged += (_, _) => Update();
        CodeEditor.PropertyChanged += (_, args) =>
        {
            if (args.Property == TextBox.TextProperty) CountLines();
        };
        CountLines();
    }

    // The activity bar can detach this panel while its draft is still open.
    public async Task<bool> ConfirmDiscardAsync(Window owner)
    {
        if (IsRunning) return false;
        if (!IsModified) return true;
        if (_busy) return false;
        try { return await ConfirmAsync(owner); }
        catch (Exception ex)
        {
            _model.ReportError(ex);
            await DialogService.MessageAsync(owner, Language.common_error, _model.Output);
            return false;
        }
    }

    private async Task<bool> ConfirmAsync(Window owner)
    {
        if (!IsModified) return true;
        int answer = await DialogService.ShowAsync(owner, Language.dialog_unsaved_title,
            $"{Language.scripting_title} — {_model.FileName}", Language.common_save, Language.dialog_dont_save, Language.common_cancel);
        return answer == 1 || answer == 0 && await SaveAsync(owner, false);
    }

    private async Task PerformAsync(Func<Window, Task> action)
    {
        if (_busy || IsRunning || TopLevel.GetTopLevel(this) is not Window owner) return;
        _busy = true;
        IsEnabled = false;
        try { await action(owner); }
        catch (Exception ex) { _model.ReportError(ex); }
        finally
        {
            IsEnabled = true;
            _busy = false;
        }
    }

    private async void NewClicked(object? sender, RoutedEventArgs e) => await PerformAsync(async owner =>
    {
        if (await ConfirmAsync(owner)) _model.NewScript();
    });

    private async void ScriptSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox { SelectedItem: ScriptFile file } picker) return;
        picker.SelectedIndex = -1;
        await PerformAsync(async owner =>
        {
            if (await ConfirmAsync(owner)) await _model.OpenAsync(file);
        });
    }

    private Task<IStorageFolder?> ScriptsFolder(Window owner) =>
        owner.StorageProvider.TryGetFolderFromPathAsync(Directory.CreateDirectory(_model.DirectoryPath).FullName);

    private async void OpenClicked(object? sender, RoutedEventArgs e) => await PerformAsync(async owner =>
    {
        using var folder = await ScriptsFolder(owner);
        var files = await owner.StorageProvider.OpenFilePickerAsync(new()
        {
            Title = Language.menu_file_open,
            SuggestedStartLocation = folder,
            FileTypeFilter = [new FilePickerFileType(Language.scripting_title)
                { Patterns = _model.Languages.Select(language => "*" + language.Extension).ToArray() }]
        });
        using var file = files.FirstOrDefault();
        if (file?.TryGetLocalPath() is { } path && await ConfirmAsync(owner))
            await _model.OpenAsync(new ScriptFile(file.Name, path));
    });

    private async void SaveClicked(object? sender, RoutedEventArgs e) => await PerformAsync(owner => SaveAsync(owner, false));
    private async void SaveAsClicked(object? sender, RoutedEventArgs e) => await PerformAsync(owner => SaveAsync(owner, true));

    private async Task<bool> SaveAsync(Window owner, bool choose)
    {
        string? path = choose ? null : _model.SavePath;
        if (path == null)
        {
            path = await PickDestinationAsync(owner, _model.SuggestedName, _model.Engine.Name, _model.Engine.Extension);
            if (path == null) return false;
        }
        await _model.SaveAsync(path);
        return true;
    }

    private async Task<string?> PickDestinationAsync(Window owner, string name, string label, string extension)
    {
        using var folder = await ScriptsFolder(owner);
        using var file = await owner.StorageProvider.SaveFilePickerAsync(new()
        {
            Title = Language.menu_file_saveas,
            SuggestedStartLocation = folder,
            SuggestedFileName = name,
            DefaultExtension = extension.TrimStart('.'),
            FileTypeChoices = [new FilePickerFileType(label) { Patterns = ["*" + extension] }],
            ShowOverwritePrompt = true
        });
        return file?.TryGetLocalPath();
    }

    private async void EditorKeyDown(object? sender, KeyEventArgs e)
    {
        var modifiers = e.KeyModifiers & ~KeyModifiers.Shift;
        if (e.Key != Key.S || modifiers is not (KeyModifiers.Control or KeyModifiers.Meta)) return;
        e.Handled = true;
        await PerformAsync(owner => SaveAsync(owner, e.KeyModifiers.HasFlag(KeyModifiers.Shift)));
        CodeEditor.Focus();
    }

    private async void ExportClicked(object? sender, RoutedEventArgs e) => await PerformAsync(async owner =>
    {
        var path = await PickDestinationAsync(owner, "API_REFERENCE.md", Language.scripting_api, ".md");
        if (path != null) await _model.ExportReferenceAsync(path);
    });

    private void RefreshClicked(object? sender, RoutedEventArgs e) => _model.Refresh();

    private async void FolderClicked(object? sender, RoutedEventArgs e) => await PerformAsync(async owner =>
    {
        var folder = Directory.CreateDirectory(_model.DirectoryPath);
        if (!await owner.Launcher.LaunchDirectoryInfoAsync(folder))
            _model.Output = string.Format(Language.scripting_error, folder.FullName);
    });
}
