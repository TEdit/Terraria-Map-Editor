using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using SkiaSharp;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit.ViewModel;
using TEdit5.Services;
using TEdit5.Services.Plugins;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Inspect;

namespace TEdit5.Views.Plugins;

internal sealed class PixelArtWindow : Window
{
    private readonly MainWindowViewModel _model;
    private readonly Image _before = new(), _after = new();
    private readonly NumericUpDown _spacing = Number(1, 100, 4), _ratio = Number(-200, 200, 0);
    private readonly NumericUpDown _x = Number(0, 100, 0), _y = Number(0, 100, 0);
    private readonly NumericUpDown _radius = Number(1, 100, 3), _sigma = Number(.1m, 100, 1, .1m);
    private readonly ComboBox _sampling = Choices(1, Language.plugin_pixelart_nearest_neighbor,
        Language.plugin_pixelart_bilinear, Language.plugin_pixelart_bicubic, Language.plugin_pixelart_lanczos,
        Language.plugin_pixelart_hermite, Language.plugin_pixelart_spline, Language.plugin_pixelart_gaussian);
    private readonly ComboBox _angle = Choices(0, Language.plugin_pixelart_no_rotation, Language.plugin_pixelart_rot_90,
        Language.plugin_pixelart_rot_180, Language.plugin_pixelart_rot_270);
    private readonly ComboBox _axis = Choices(0, Language.plugin_pixelart_x_axis, Language.plugin_pixelart_y_axis);
    private readonly CheckBox _tiles = Check(Language.plugin_pixelart_use_tiles, true);
    private readonly CheckBox _walls = Check(Language.plugin_pixelart_use_walls, true);
    private readonly CheckBox _safe = Check(Language.plugin_pixelart_build_safe, true);
    private readonly CheckBox _unique = Check(Language.plugin_pixelart_unique_colors, true);
    private readonly CheckBox _schematic = Check(Language.plugin_pixelart_generate_schematic);
    private readonly CheckBox _statistics = Check(Language.plugin_pixelart_gather_statistics, true);
    private readonly CheckBox _showProgress = Check(Language.plugin_pixelart_progress_bar);
    private readonly CheckBox _grid = Check(Language.settings_show_grid);
    private readonly CheckBox _backdrop = Check(Language.plugin_pixelart_backdrop);
    private readonly TextBlock _counts = Label(""), _stats = Label(""), _path = Label(""), _saved = Label("");
    private readonly TextBlock _appliedRatio = new() { Text = "0", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
    private readonly ProgressBar _progress = new() { Maximum = 100, IsVisible = false, Height = 5 };
    private readonly Button _convert, _save, _copy, _overwrite, _saveImage, _remove;
    private readonly Border _swatch = new() { Width = 22, Height = 16, Background = Brushes.Red };
    private readonly StackPanel _settings = new() { Spacing = 5, Margin = new Thickness(0, 0, 12, 0) };
    private MapMaterial[] _all = [], _palette = [];
    private SKColor _color = SKColors.Red;
    private CancellationTokenSource? _work;
    private PixelArtResult? _result;
    private SKBitmap? _original, _scaled;
    private string? _target;
    private bool _closed, _resizing;

    public PixelArtWindow(MainWindowViewModel model)
    {
        _model = model;
        Title = Language.plugin_pixelart_title;
        Width = 960; Height = 620; MinWidth = 480; MinHeight = 320;
        Opened += (_, _) =>
        {
            if (Screens.ScreenFromWindow(this) is not { } screen) return;
            Width = Math.Min(Width, screen.WorkingArea.Width / screen.Scaling * .95);
            Height = Math.Min(Height, screen.WorkingArea.Height / screen.Scaling * .9);
        };
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _convert = Action(Language.plugin_pixelart_convert_button, ConvertAsync);
        _save = Action(Language.plugin_pixelart_save_schematic, () => SaveSchematicAsync(false));
        _overwrite = Action(Language.plugin_pixelart_overwrite_existing, () => SaveSchematicAsync(true));
        _copy = Action(Language.plugin_pixelart_copy_to_clipboard, CopyAsync);
        _saveImage = Action(Language.plugin_pixelart_save_image, SaveImageAsync);
        _remove = Action(Language.plugin_pixelart_del_null_colors, () =>
        {
            var used = _result!.Image.Pixels.ToHashSet();
            SetPalette(_palette.Where(m => used.Contains(m.Color)).ToArray());
            return Task.CompletedTask;
        });
        var gridColor = Action(Language.plugin_pixelart_grid_color, PickColorAsync);
        var browse = Action(Language.plugin_pixelart_open_new_image, BrowseAsync);
        var resize = Action(Language.plugin_pixelart_set_new_ratio, ResizeAsync);
        var reset = Action(Language.plugin_pixelart_reset_colors, () => { Filter(); return Task.CompletedTask; });
        ToolTip.SetTip(browse, Language.plugin_pixelart_open_new_image_tooltip);
        ToolTip.SetTip(resize, Language.plugin_pixelart_set_new_ratio_tooltip);
        ToolTip.SetTip(reset, Language.plugin_pixelart_reset_colors_tooltip);
        ToolTip.SetTip(gridColor, Language.plugin_pixelart_grid_color_tooltip);
        ToolTip.SetTip(_copy, Language.plugin_pixelart_copy_to_clipboard_tooltip);
        ToolTip.SetTip(_saveImage, Language.plugin_pixelart_save_image_tooltip);
        ToolTip.SetTip(_overwrite, Language.plugin_pixelart_overwrite_existing_tooltip);
        ToolTip.SetTip(_convert, Language.plugin_pixelart_convert_tooltip);
        ToolTip.SetTip(_remove, Language.plugin_pixelart_del_null_colors_tooltip);
        ToolTip.SetTip(_grid, Language.plugin_pixelart_show_grid_tooltip);
        ToolTip.SetTip(_backdrop, Language.plugin_pixelart_backdrop_tooltip);
        ToolTip.SetTip(_x, Language.plugin_pixelart_grid_x_offset_tooltip);
        ToolTip.SetTip(_y, Language.plugin_pixelart_grid_y_offset_tooltip);
        ToolTip.SetTip(_radius, Language.plugin_pixelart_change_a_tooltip);
        ToolTip.SetTip(_sigma, Language.plugin_pixelart_change_sigma_tooltip);
        ToolTip.SetTip(_schematic, Language.plugin_pixelart_generate_schematic_tooltip);
        ToolTip.SetTip(_statistics, Language.plugin_pixelart_gather_statistics_tooltip);
        ToolTip.SetTip(_showProgress, Language.plugin_pixelart_progress_bar_tooltip);
        gridColor.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
            Children = { _swatch, Label(Language.plugin_pixelart_grid_color) } };
        _settings.Children.AddRange([
            Heading(Language.plugin_pixelart_basic_config), browse, _path,
            Field(Language.plugin_pixelart_spacing, _spacing), Field(Language.plugin_pixelart_new_ratio_level, _ratio),
            new WrapPanel { Children = { resize, _appliedRatio } },
            _schematic, _statistics, _showProgress, Heading(Language.plugin_pixelart_scaling_mode), _sampling,
            Field(Language.plugin_pixelart_change_a_tooltip, _radius), Field(Language.plugin_pixelart_change_sigma_tooltip, _sigma),
            Heading(Language.plugin_pixelart_schematic_rotation), _angle, Label(Language.plugin_pixelart_world_axis), _axis,
            Heading(Language.plugin_pixelart_color_filter_settings), _tiles, _walls, _safe, _unique, _counts,
            _remove, reset,
            Heading(Language.plugin_pixelart_grid_options), _grid, _backdrop, gridColor,
            Field(Language.plugin_pixelart_grid_x_offset, _x), Field(Language.plugin_pixelart_grid_y_offset, _y),
            Heading(Language.plugin_pixelart_statistics), _stats, _saveImage, _copy, _save, _overwrite, _saved
        ]);
        foreach (var check in new[] { _tiles, _walls, _safe, _unique })
            check.IsCheckedChanged += (_, _) => Filter();
        _sampling.SelectionChanged += (_, _) => UpdateActions();
        _showProgress.IsCheckedChanged += (_, _) => _progress.IsVisible = _showProgress.IsChecked == true;
        var pane = new DockPanel();
        var actions = new StackPanel { Spacing = 6, Margin = new Thickness(0, 8, 12, 0), Children = { _progress, _convert } };
        DockPanel.SetDock(actions, Dock.Bottom);
        pane.Children.Add(actions);
        pane.Children.Add(new ScrollViewer { Content = _settings, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        var previews = new Grid { RowDefinitions = new("*,*"), RowSpacing = 12 };
        Grid.SetRow(_after, 1);
        previews.Children.Add(_before); previews.Children.Add(_after);
        Grid.SetColumn(previews, 1);
        Content = new Grid { Margin = new Thickness(14), ColumnDefinitions = new("280,*"), ColumnSpacing = 8,
            Children = { pane, previews } };
        DragDrop.SetAllowDrop(_before, true);
        _before.AddHandler(DragDrop.DragOverEvent, (_, e) =>
            e.DragEffects = _work == null && !_resizing ? DragDropEffects.Copy : DragDropEffects.None);
        _before.AddHandler(DragDrop.DropEvent, async (_, e) =>
        {
            if (_work == null && !_resizing && e.DataTransfer.TryGetFiles()?.FirstOrDefault()?.TryGetLocalPath() is { } path)
                await GuardAsync(() => LoadAsync(path));
        });
        Opened += async (_, _) => await GuardAsync(async () =>
        {
            _all = await Task.Run(() => MapMaterial.Read(Path.Combine(AppContext.BaseDirectory, "MapColors.xml")));
            if (_closed) return;
            Filter();
            if (_original == null) await LoadAsync(null);
        });
        Closed += (_, _) =>
        {
            _closed = true;
            if (_work != null) _work.Cancel();
            else if (!_resizing) ReleaseImages();
        };
        UpdateActions();
    }

    private static NumericUpDown Number(decimal min, decimal max, decimal initial, decimal step = 1) =>
        new() { Minimum = min, Maximum = max, Value = initial, Increment = step, Width = 96,
            FormatString = step == 1 ? "0" : "0.##", ClipValueToMinMax = true };
    private static ComboBox Choices(int index, params string[] items) =>
        new() { ItemsSource = items, SelectedIndex = index, HorizontalAlignment = HorizontalAlignment.Stretch };
    private static TextBlock Label(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private static TextBlock Heading(string text) => new() { Text = text, FontWeight = FontWeight.SemiBold,
        TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 2) };
    private static CheckBox Check(string text, bool value = false) => new() { Content = Label(text), IsChecked = value };
    private static Grid Field(string text, Control control)
    {
        Grid.SetColumn(control, 1);
        return new() { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 6, Children = { Label(text), control } };
    }
    private Button Action(string text, Func<Task> run)
    {
        var button = new Button { Content = Label(text), HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center };
        button.Click += async (_, _) => await GuardAsync(run);
        return button;
    }

    private async Task GuardAsync(Func<Task> run)
    {
        try { await run(); }
        catch (Exception ex) { if (!_closed) await MessageAsync(string.Format(Language.plugin_pixelart_error, ex.Message)); }
    }
    private Task MessageAsync(string text) => DialogService.MessageAsync(this, Language.plugin_pixelart_menu, text);

    private void Filter() => SetPalette(MapMaterial.Filter(_all, _tiles.IsChecked == true, _walls.IsChecked == true,
        _safe.IsChecked == true, _unique.IsChecked == true));
    private void SetPalette(MapMaterial[] palette)
    {
        _palette = palette;
        _counts.Text = $"{Language.plugin_pixelart_total_colors} {_all.Length:N0}\n{Language.plugin_pixelart_filtered_colors} {_palette.Length:N0}";
    }
    private void UpdateActions()
    {
        _radius.IsEnabled = _sampling.SelectedIndex == (int)PixelSampling.Lanczos;
        _sigma.IsEnabled = _sampling.SelectedIndex == (int)PixelSampling.Gaussian;
        _convert.IsEnabled = _original != null && !_resizing;
        _settings.IsEnabled = _work == null && !_resizing;
        _convert.Content = Label(_work == null ? Language.plugin_pixelart_convert_button : Language.plugin_pixelart_cancel_conversion);
        _saveImage.IsEnabled = _remove.IsEnabled = _result != null;
        _copy.IsEnabled = _save.IsEnabled = _result?.Schematic != null;
        _overwrite.IsEnabled = _save.IsEnabled && _target != null;
    }

    private static void Preview(Image image, SKBitmap? bitmap)
    {
        var old = image.Source as Bitmap;
        image.Source = bitmap == null ? null : new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Premul, bitmap.GetPixels(),
            new PixelSize(bitmap.Width, bitmap.Height), new Vector(96, 96), bitmap.RowBytes);
        old?.Dispose();
    }

    private void ReleaseImages()
    {
        Preview(_before, null); Preview(_after, null);
        _result?.Dispose(); _scaled?.Dispose(); _original?.Dispose();
    }

    private async Task BrowseAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new() { Title = Language.plugin_pixelart_open_new_image,
            FileTypeFilter = [FilePickerFileTypes.ImageAll, FilePickerFileTypes.All] });
        if (files.FirstOrDefault() is not { } file) return;
        if (file.TryGetLocalPath() is { } path)
            await LoadAsync(path);
        else
        {
            await using var stream = await file.OpenReadAsync();
            using var buffered = new MemoryStream();
            await stream.CopyToAsync(buffered);
            buffered.Position = 0;
            LoadFromStream(buffered, file.Name);
        }
    }

    private void ResetOutput()
    {
        Preview(_after, null);
        _result?.Dispose();
        _result = null;
        _stats.Text = "";
        _progress.Value = 0;
    }

    internal Task LoadAsync(string? path)
    {
        if (_closed || _work != null || _resizing) return Task.CompletedTask;
        using var stream = path == null ? AssetLoader.Open(new Uri("avares://TEdit5/Assets/globeTest.png")) : File.OpenRead(path);
        LoadFromStream(stream, path ?? Language.plugin_pixelart_default);
        return Task.CompletedTask;
    }

    private void LoadFromStream(Stream stream, string displayPath)
    {
        if (_closed || _work != null || _resizing) return;
        using var codec = SKCodec.Create(stream) ?? throw new InvalidDataException();
        var image = SKBitmap.Decode(codec, new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888,
            SKAlphaType.Premul)) ?? throw new InvalidDataException();
        try { Preview(_before, image); }
        catch { image.Dispose(); throw; }
        _original?.Dispose(); _original = image;
        _scaled?.Dispose(); _scaled = null;
        ResetOutput();
        _target = null;
        _saved.Text = "";
        _path.Text = $"{Language.plugin_pixelart_current_image} {displayPath}";
        _ratio.Value = 0;
        _appliedRatio.Text = "0";
        UpdateActions();
    }

    internal async Task ResizeAsync()
    {
        if (_original is not { } original || _closed || _resizing || _work != null) return;
        int factor = (int)(_ratio.Value ?? 0);
        int Scale(int n) => factor < 0 ? Math.Max(1, n / -factor) : checked(n * factor);
        SKBitmap? next = null;
        var previousRatio = _appliedRatio.Text;
        _resizing = true;
        _appliedRatio.Text = Language.plugin_pixelart_calc;
        UpdateActions();
        try
        {
            if (Math.Abs(factor) > 1)
            {
                int w = Scale(original.Width), h = Scale(original.Height);
                if ((long)w * h > Array.MaxLength / 4) throw new OverflowException();
                next = await Task.Run(() => original.Resize(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul),
                    new SKSamplingOptions(SKFilterMode.Linear)) ?? throw new InvalidDataException());
            }
            if (_closed) return;
            Preview(_before, next ?? original);
            _scaled?.Dispose();
            _scaled = next;
            next = null;
            ResetOutput();
            _appliedRatio.Text = factor.ToString();
        }
        catch
        {
            _appliedRatio.Text = previousRatio;
            throw;
        }
        finally
        {
            next?.Dispose();
            _resizing = false;
            if (_closed) ReleaseImages();
            else UpdateActions();
        }
    }

    internal async Task ConvertAsync()
    {
        if (_closed || _resizing || _original == null) return;
        if (_work != null) { _work.Cancel(); return; }
        if (_palette.Length == 0) { await MessageAsync(Language.plugin_pixelart_error_color_filter_zero); return; }
        using var work = _work = new CancellationTokenSource();
        try
        {
            UpdateActions();
            _progress.Value = 0;
            var options = new PixelArtOptions((int)(_spacing.Value ?? 4), (PixelSampling)_sampling.SelectedIndex,
                (int)(_radius.Value ?? 3), (double)(_sigma.Value ?? 1), _angle.SelectedIndex, _axis.SelectedIndex == 1,
                _backdrop.IsChecked == true, _grid.IsChecked == true ? _color : null, (int)(_x.Value ?? 0), (int)(_y.Value ?? 0),
                _schematic.IsChecked == true);
            var progress = _showProgress.IsChecked == true ? new Progress<int>(n => { if (_work == work) _progress.Value = n; }) : null;
            var source = _scaled ?? _original!;
            var palette = _palette;
            var result = await Task.Run(() => options.Convert(source, palette, work.Token, progress));
            if (work.IsCancellationRequested) { result.Dispose(); return; }
            _result?.Dispose(); _result = result;
            Preview(_after, result.Image);
            _progress.Value = 100;
            _stats.Text = $"{Language.plugin_pixelart_total_width} {result.Width:N0}\n{Language.plugin_pixelart_total_height} {result.Height:N0}";
            if (_statistics.IsChecked == true) _stats.Text += $"\n{Language.plugin_pixelart_total_blocks} {result.Blocks:N0}";
        }
        catch (OperationCanceledException) { if (!_closed) await MessageAsync(Language.plugin_pixelart_render_cancelled); }
        finally
        {
            _work = null;
            if (_closed) ReleaseImages();
            else UpdateActions();
        }
    }

    private async Task SaveImageAsync()
    {
        var result = _result;
        if (result == null) return;
        var choices = new FilePickerFileType[]
            { FilePickerFileTypes.ImagePng, FilePickerFileTypes.ImageJpg, new("BMP") { Patterns = ["*.bmp"] } };
        if (await PlatformHost.Current.TrySaveGeneratedFileAsync(
                this, Language.dialog_save_pixelart, "png", "ImageOut", choices,
                path => { result.SaveImage(path); return Task.CompletedTask; }) is (true, var saved, _))
        {
            if (saved) await MessageAsync(Language.plugin_pixelart_image_completed);
            return;
        }
        var file = await StorageProvider.SaveFilePickerAsync(new() { Title = Language.dialog_save_pixelart,
            SuggestedFileName = "ImageOut", DefaultExtension = "png", FileTypeChoices = choices });
        if (_closed || !ReferenceEquals(result, _result) || file?.TryGetLocalPath() is not { } path) return;
        result.SaveImage(path);
        await MessageAsync(Language.plugin_pixelart_image_completed);
    }

    private async Task SaveSchematicAsync(bool overwrite)
    {
        var schematic = _result?.Schematic;
        if (schematic == null) return;
        string? path = _target;
        if (!overwrite)
        {
            var choices = new FilePickerFileType[] { new(Language.dialog_export_schematic) { Patterns = ["*.TEditSch"] } };
            if (await PlatformHost.Current.TrySaveGeneratedFileAsync(
                    this, Language.dialog_export_schematic, "TEditSch", "PixelArt", choices,
                    p => { schematic.Save(p, _model.SelectedDocument?.World.Version ?? WorldConfiguration.CompatibleVersion); return Task.CompletedTask; })
                is (true, var saved, var name))
            {
                if (saved)
                {
                    _saved.Text = $"{Language.plugin_pixelart_save_directory} {name}";
                    await MessageAsync(Language.plugin_pixelart_schematic_saved);
                }
                return;
            }
            var folder = Path.Combine(Path.GetDirectoryName(WorldExplorerViewModel.DefaultWorldFolder())!, "Schematics");
            var file = await StorageProvider.SaveFilePickerAsync(new() { Title = Language.dialog_export_schematic,
                SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(Directory.CreateDirectory(folder).FullName),
                DefaultExtension = "TEditSch", FileTypeChoices = choices });
            path = file?.TryGetLocalPath();
        }
        if (_closed || path == null || !ReferenceEquals(schematic, _result?.Schematic)) return;
        SaveSchematic(path);
        await MessageAsync(overwrite ? Language.plugin_pixelart_schematic_overwritten : Language.plugin_pixelart_schematic_saved);
    }

    internal void SaveSchematic(string path)
    {
        if (_result?.Schematic is not { } schematic) return;
        schematic.Save(path, _model.SelectedDocument?.World.Version ?? WorldConfiguration.CompatibleVersion);
        _target = path;
        _saved.Text = $"{Language.plugin_pixelart_save_directory} {path}";
        UpdateActions();
    }

    private async Task CopyAsync()
    {
        if (!_model.CanEdit || _model.SelectedDocument is not { } doc)
        {
            await MessageAsync(Language.plugin_pixelart_error_requires_world);
            return;
        }
        var buffer = _result!.Schematic!.Clone();
        buffer.Name = Language.plugin_pixelart_menu;
        doc.Schematics.Add(buffer);
        doc.SelectedSchematic = buffer;
        doc.OpenPanel(SidebarTab.Clipboard);
        await MessageAsync(Language.plugin_pixelart_schematic_copied);
    }

    private async Task PickColorAsync()
    {
        var picker = new Window { Title = Language.plugin_pixelart_grid_color, Width = 340,
            SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var sample = new Border { Background = _swatch.Background, Height = 30 };
        Slider Channel(byte initial) => new() { Maximum = 255, Value = initial, TickFrequency = 1, IsSnapToTickEnabled = true, Width = 180 };
        var red = Channel(_color.Red); var green = Channel(_color.Green); var blue = Channel(_color.Blue);
        SKColor ColorValue() => new((byte)red.Value, (byte)green.Value, (byte)blue.Value);
        foreach (var slider in new[] { red, green, blue })
            slider.ValueChanged += (_, _) => sample.Background = new SolidColorBrush(Color.FromUInt32((uint)ColorValue()));
        var ok = new Button { Content = Language.common_ok, IsDefault = true };
        ok.Click += (_, _) => picker.Close(true);
        picker.Content = new StackPanel { Spacing = 8, Margin = new Thickness(16), Children =
            { sample, Field(Language.tool_paint_wire_red, red), Field(Language.tool_paint_wire_green, green),
                Field(Language.tool_paint_wire_blue, blue), ok } };
        if (await picker.ShowDialog<bool>(this)) { _color = ColorValue(); _swatch.Background = sample.Background; }
    }
}
