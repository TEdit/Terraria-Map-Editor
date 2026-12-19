using TEdit.Editor.Edits;
using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using TEdit.Editor.Clipboard;
using TEdit.Properties;
using TEdit.Render;
using TEdit.ViewModel;
using TEdit5.Services;
using TEdit5.Services.Plugins;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Inspect;
using static TEdit5.Views.Plugins.TerrainDialogs;

namespace TEdit5.Views.Plugins;

internal static class StatueDialog
{
    public static async Task ShowAsync(Window owner, DocumentViewModel doc)
    {
        var form = new TerrainDialogs(owner, Language.plugin_textstatue_title, Language.plugin_textstatue_add_to_clipboard, 510, 455);
        var alignment = form.Add(new WrapPanel());
        var text = form.Add(new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 180 });
        form.Submit.IsDefault = false;
        form.Submit.IsEnabled = false;
        text.TextChanged += (_, _) => form.Submit.IsEnabled = !string.IsNullOrWhiteSpace(text.Text);
        void Align(string label, TextAlignment value)
        {
            var option = new RadioButton { Content = Label(label), IsChecked = value == TextAlignment.Left };
            option.IsCheckedChanged += (_, _) => { if (option.IsChecked == true) text.TextAlignment = value; };
            alignment.Children.Add(option);
        }
        Align(Language.common_left, TextAlignment.Left);
        Align(Language.common_center, TextAlignment.Center);
        Align(Language.common_right, TextAlignment.Right);

        NumericUpDown Number(string label, int value, int min, int max)
        {
            var caption = Label(label);
            caption.VerticalAlignment = VerticalAlignment.Center;
            var number = new NumericUpDown { Minimum = min, Maximum = max, Value = value, Increment = 1, FormatString = "0" };
            Grid.SetColumn(number, 1);
            form.Add(new Grid { ColumnDefinitions = new ColumnDefinitions("*,105"), ColumnSpacing = 8, Children = { caption, number } });
            return number;
        }
        var lines = Number(Language.plugin_textstatue_line_spacing, 1, 0, 50);
        var letters = Number(Language.plugin_textstatue_letter_spacing, 0, 0, 50);
        var length = Number(Language.plugin_textstatue_max_line_length, 64, 1, 400);
        if (!await form.ShowDialog<bool>(owner) || string.IsNullOrWhiteSpace(text.Text)) return;
        var align = text.TextAlignment switch
        {
            TextAlignment.Center => StatueAlignment.Center, TextAlignment.Right => StatueAlignment.Right, _ => StatueAlignment.Left
        };
        var schematic = StatueGenerator.Generate(text.Text, (int)(lines.Value ?? 1), (int)(letters.Value ?? 0),
            (int)(length.Value ?? 64), align);
        doc.Schematics.Add(schematic);
        doc.SelectedSchematic = schematic;
        doc.OpenPanel(SidebarTab.Clipboard);
    }
}

internal sealed class HouseGeneratorWindow : Window
{
    private readonly Func<DocumentViewModel?> _current;
    private readonly ObservableCollection<HouseTemplate> _templates = [];
    private readonly ComboBox _template = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ListBox _imported = new() { Height = 100 };
    private readonly Image _preview = new() { Stretch = Stretch.Uniform, Margin = new Thickness(0, 6) };
    private readonly Button _generate = ActionButton(Language.common_generate);
    private readonly Button _copy = ActionButton(Language.menu_edit_copy);
    private readonly Button _save = ActionButton(Language.common_save);
    private readonly Button _saveAs = ActionButton(Language.menu_file_saveas);
    private readonly Button _remove = ActionButton(Language.common_remove);
    private readonly Button _clear = ActionButton(Language.common_clear);
    private readonly TextBlock _output = Label("");
    private readonly CheckBox _sync = new() { IsChecked = true, Content = Label(Language.plugin_housegen_sync_groups) };
    private readonly StackPanel _zones = new() { Spacing = 5 };
    private readonly System.Collections.Generic.List<(Slider Slider, NumericUpDown Number)> _controls = [];
    private HouseVariants? _variants;
    private string? _target;
    private bool _updating;
    internal ClipboardBuffer? Result { get; private set; }

    public HouseGeneratorWindow(Func<DocumentViewModel?> current)
    {
        _current = current;
        Title = Language.plugin_housegen_title;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Width = 810;
        Height = 575;
        MinWidth = 290;
        MinHeight = 300;
        _template.ItemsSource = _imported.ItemsSource = _templates;
        _template.PlaceholderText = Language.plugin_housegen_import_hint;
        _template.SelectionChanged += (_, _) =>
        {
            _imported.SelectedIndex = _template.SelectedIndex;
            _generate.IsEnabled = _remove.IsEnabled = _template.SelectedIndex >= 0;
            ClearResult();
        };
        _imported.SelectionChanged += (_, _) =>
        {
            if (_imported.SelectedIndex >= 0) _template.SelectedIndex = _imported.SelectedIndex;
        };
        _generate.IsEnabled = _remove.IsEnabled = false;
        _remove.Click += (_, _) =>
        {
            int index = _template.SelectedIndex;
            if (index < 0) return;
            _templates.RemoveAt(index);
            _template.SelectedIndex = Math.Min(index, _templates.Count - 1);
        };
        _clear.Click += (_, _) => ClearResult();
        _sync.IsCheckedChanged += (_, _) =>
        {
            if (_variants == null) return;
            _variants.Synchronize(_sync.IsChecked == true);
            Refresh();
        };
        _save.Click += async (_, _) => await SaveAsync(false);
        _saveAs.Click += async (_, _) => await SaveAsync(true);
        _generate.Click += Generate;
        _copy.Click += (_, _) =>
        {
            if (Result == null || current() is not { } doc) return;
            var snapshot = Result.Clone();
            doc.Schematics.Add(snapshot);
            doc.SelectedSchematic = snapshot;
            doc.OpenPanel(SidebarTab.Clipboard);
        };
        ClearResult();

        var import = ActionButton(Language.plugin_housegen_add);
        var browse = ActionButton(Language.common_browse);
        ToolTip.SetTip(import, Language.dialog_import_housegen_schematic);
        ToolTip.SetTip(browse, Language.dialog_import_housegen_schematic);
        import.Click += Import;
        browse.Click += Import;
        var close = ActionButton(Language.common_cancel);
        close.IsCancel = true;
        close.Click += (_, _) => Hide();
        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Children = { close, _generate, _copy } };
        var picker = new DockPanel { Children = { browse, _template } };
        DockPanel.SetDock(browse, Dock.Right);
        var caption = Label(Language.plugin_housegen_preview);
        DockPanel.SetDock(caption, Dock.Top);
        DockPanel.SetDock(picker, Dock.Bottom);
        RenderOptions.SetBitmapInterpolationMode(_preview, BitmapInterpolationMode.None);
        var left = new DockPanel { Children = { caption, picker, _preview } };
        var right = new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = new StackPanel
            {
                Spacing = 5, Margin = new Thickness(0, 0, 12, 0),
                Children =
                {
                    _zones, new Separator(), Label(Language.plugin_housegen_schematics),
                    new WrapPanel { Children = { import, _save, _saveAs } }, _imported, _remove,
                    _output, _clear
                }
            }
        };
        var body = new Grid { Children = { left, right }, ColumnSpacing = 12, RowSpacing = 8 };
        bool? stacked = null;
        void Reflow(double width)
        {
            bool narrow = width < 615;
            if (narrow == stacked) return;
            stacked = narrow;
            body.ColumnDefinitions = new(narrow ? "*" : "*,290");
            body.RowDefinitions = new(narrow ? "*,1.4*" : "*");
            Grid.SetRow(right, narrow ? 1 : 0);
            Grid.SetColumn(right, narrow ? 0 : 1);
        }
        Reflow(Width);
        SizeChanged += (_, args) => Reflow(args.NewSize.Width);
        DockPanel.SetDock(actions, Dock.Bottom);
        Content = new DockPanel { Margin = new Thickness(12), Children = { actions, body } };

        Closing += (_, e) =>
        {
            if (e.CloseReason != WindowCloseReason.WindowClosing) return;
            e.Cancel = true;
            Hide();
        };
        Closed += (_, _) => (_preview.Source as Bitmap)?.Dispose();
    }

    private async void Import(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        try
        {
            var folder = Path.Combine(Path.GetDirectoryName(WorldExplorerViewModel.DefaultWorldFolder())!, "Schematics", "Generator");
            var files = await StorageProvider.OpenFilePickerAsync(new()
            {
                Title = Language.dialog_import_housegen_schematic,
                SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(Directory.CreateDirectory(folder).FullName),
                FileTypeFilter = [new FilePickerFileType(Language.dialog_import_housegen_schematic) { Patterns = ["*.TEditHGSch", "*.tedithgsch"] }]
            });
            if (files.FirstOrDefault()?.TryGetLocalPath() is { } path) await ImportAsync(path);
        }
        catch (Exception e) { await DialogService.MessageAsync(this, Language.common_error, e.Message); }
    }

    internal async Task ImportAsync(string path)
    {
        var template = await Task.Run(() => HouseTemplate.Load(path));
        _templates.Add(template);
        _template.SelectedItem = template;
    }

    private void ClearResult()
    {
        _variants = null;
        _target = null;
        Result = null;
        _output.Text = "";
        _zones.Children.Clear();
        _controls.Clear();
        _copy.IsEnabled = _save.IsEnabled = _saveAs.IsEnabled = _clear.IsEnabled = false;
        var previous = _preview.Source as Bitmap;
        _preview.Source = null;
        previous?.Dispose();
    }

    private async void Generate(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if (_template.SelectedItem is not HouseTemplate template) return;
        try
        {
            var build = template.GenerateVariants(Random.Shared, _sync.IsChecked == true);
            _variants = build;
            _zones.Children.Clear();
            _controls.Clear();
            for (int i = 0; i < build.Parts.Count; i++)
            {
                if (i == build.FirstRoof)
                {
                    _sync.IsEnabled = build.Parts.Count - i > 1;
                    _zones.Children.Add(_sync);
                }
                AddZone(i, build.Parts[i], build.VariantCount - 1);
            }
            Refresh();
        }
        catch (Exception e)
        {
            ClearResult();
            await DialogService.MessageAsync(this, Language.common_error, e.Message);
        }
    }

    private void AddZone(int index, HousePart part, int maximum)
    {
        var name = string.IsNullOrWhiteSpace(part.Name) ? $"({part.X}, {part.Y})" : part.Name;
        var slider = new Slider { Minimum = 0, Maximum = maximum, SmallChange = 1, LargeChange = 1,
            TickFrequency = 1, IsSnapToTickEnabled = true, IsEnabled = maximum > 0 };
        var number = new NumericUpDown { Minimum = 0, Maximum = maximum, Increment = 1, FormatString = "0",
            ClipValueToMinMax = true, Width = 100, IsEnabled = maximum > 0 };
        Avalonia.Automation.AutomationProperties.SetName(slider, name);
        Avalonia.Automation.AutomationProperties.SetName(number, name);
        Grid.SetColumn(number, 1);
        _zones.Children.Add(Label(name));
        _zones.Children.Add(new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 6, Children = { slider, number } });
        _controls.Add((slider, number));
        slider.ValueChanged += (_, _) => Set((int)Math.Round(slider.Value));
        number.ValueChanged += (_, _) => { if (number.Value is { } value) Set((int)Math.Clamp(value, 0, maximum)); };
        void Set(int value)
        {
            if (_updating || _variants == null || _variants[index] == value) return;
            _variants[index] = value;
            Refresh();
        }
    }

    private void Refresh()
    {
        if (_variants == null) return;
        _updating = true;
        try
        {
            for (int i = 0; i < _controls.Count; i++)
            {
                _controls[i].Slider.Value = _variants[i];
                _controls[i].Number.Value = _variants[i];
            }
            var generated = _variants.Render();
            var image = Preview(generated);
            var previous = _preview.Source as Bitmap;
            _preview.Source = image;
            previous?.Dispose();
            Result = generated;
            _output.Text = _target ?? $"{generated.Name} ({generated.Size.X} × {generated.Size.Y})";
            _copy.IsEnabled = _save.IsEnabled = _saveAs.IsEnabled = _clear.IsEnabled = true;
        }
        finally { _updating = false; }
    }

    private async Task SaveAsync(bool choosePath)
    {
        if (Result == null) return;
        try
        {
            var path = _target;
            if (choosePath || path == null)
            {
                var folder = Path.Combine(Path.GetDirectoryName(WorldExplorerViewModel.DefaultWorldFolder())!, "Schematics");
                var file = await StorageProvider.SaveFilePickerAsync(new()
                {
                    Title = Language.dialog_export_schematic, DefaultExtension = "TEditSch",
                    SuggestedFileName = path == null ? Result.Name : Path.GetFileName(path),
                    SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(Directory.CreateDirectory(folder).FullName),
                    FileTypeChoices = [new(Language.dialog_export_schematic) { Patterns = ["*.TEditSch", "*.teditsch"] }],
                    ShowOverwritePrompt = false
                });
                path = file?.TryGetLocalPath();
            }
            if (path != null) await ExportAsync(path);
        }
        catch (Exception e) { await DialogService.MessageAsync(this, Language.common_error, e.Message); }
    }

    internal async Task<bool> ExportAsync(string path)
    {
        if (Result is not { } result || _current() is not { } doc) return false;
        if (!path.EndsWith(".TEditSch", StringComparison.OrdinalIgnoreCase)) path += ".TEditSch";
        bool overwrite = File.Exists(path);
        if (overwrite && !await DialogService.ConfirmAsync(this, Language.plugin_pixelart_overwrite_existing, path))
            return false;
        if (Result != result || _current() != doc) return false;
        using var operation = doc.TryBeginOperation(Language.dialog_export_schematic);
        if (operation == null) return false;
        // Save under the final file name for the embedded schematic metadata. Stage it
        // beside the destination to avoid truncating an existing file on failure.
        var staging = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, Path.GetRandomFileName()));
        var temp = Path.Combine(staging.FullName, Path.GetFileName(path));
        try
        {
            await Task.Run(() => result.Clone().Save(temp, doc.World.Version, doc.World.TwldData));
            File.Move(temp, path, overwrite);
            if (Result == result) _output.Text = _target = path;
            return true;
        }
        finally
        {
            File.Delete(temp);
            staging.Delete();
        }
    }

    private static unsafe Bitmap Preview(ClipboardBuffer result)
    {
        var size = new PixelSize(result.Size.X, result.Size.Y);
        var pixels = new Microsoft.Xna.Framework.Color[checked(size.Width * size.Height)];
        for (int x = 0; x < size.Width; x++)
            for (int y = 0; y < size.Height; y++)
                pixels[y * size.Width + x] = PixelMap.GetTileColor(result.Tiles[x, y], Microsoft.Xna.Framework.Color.Transparent);
        fixed (Microsoft.Xna.Framework.Color* data = pixels)
            return new Bitmap(PixelFormat.Rgba8888, AlphaFormat.Premul, (IntPtr)data, size, new Vector(96, 96), size.Width * 4);
    }
}
