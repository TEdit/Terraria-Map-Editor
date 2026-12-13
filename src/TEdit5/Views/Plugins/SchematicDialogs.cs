using System;
using System.Collections.ObjectModel;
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
    private readonly ObservableCollection<HouseTemplate> _templates = [];
    private readonly ComboBox _template = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Image _preview = new() { Stretch = Stretch.Uniform, Margin = new Thickness(0, 6) };
    private readonly Button _generate = ActionButton(Language.common_generate);
    private readonly Button _copy = ActionButton(Language.menu_edit_copy);
    private ClipboardBuffer? _result;

    public HouseGeneratorWindow(Func<DocumentViewModel?> current)
    {
        Title = Language.plugin_housegen_title;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Width = 490;
        Height = 475;
        MinWidth = 290;
        MinHeight = 260;
        _template.ItemsSource = _templates;
        _template.SelectionChanged += (_, _) => _generate.IsEnabled = _template.SelectedItem != null;
        _template.PlaceholderText = Language.plugin_housegen_import_hint;
        _generate.IsEnabled = _copy.IsEnabled = false;
        var import = ActionButton(Language.plugin_housegen_add);
        ToolTip.SetTip(import, Language.dialog_import_housegen_schematic);
        import.Click += Import;
        var close = ActionButton(Language.common_cancel);
        close.IsCancel = true;
        close.Click += (_, _) => Hide();
        _generate.Click += Generate;
        _copy.Click += (_, _) =>
        {
            if (_result == null || current() is not { } doc) return;
            doc.Schematics.Add(_result);
            doc.SelectedSchematic = _result;
            doc.OpenPanel(SidebarTab.Clipboard);
        };

        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Children = { close, _generate, _copy } };
        var header = new StackPanel { Spacing = 5, Children = {
            Label(Language.plugin_housegen_schematics), new DockPanel { Children = { import, _template } },
            Label(Language.plugin_housegen_preview)
        } };
        DockPanel.SetDock(import, Dock.Right);
        DockPanel.SetDock(actions, Dock.Bottom);
        DockPanel.SetDock(header, Dock.Top);
        RenderOptions.SetBitmapInterpolationMode(_preview, BitmapInterpolationMode.None);
        Content = new DockPanel { Margin = new Thickness(12), Children = { actions, header, _preview } };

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
            var files = await StorageProvider.OpenFilePickerAsync(new()
            {
                Title = Language.dialog_import_housegen_schematic,
                FileTypeFilter = [new FilePickerFileType(Language.dialog_import_housegen_schematic) { Patterns = ["*.TEditHGSch", "*.tedithgsch"] }]
            });
            if (files.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
            var template = await Task.Run(() => HouseTemplate.Load(path));
            _templates.Add(template);
            _template.SelectedItem = template;
        }
        catch (Exception e) { await DialogService.MessageAsync(this, Language.common_error, e.Message); }
    }

    private async void Generate(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if (_template.SelectedItem is not HouseTemplate template) return;
        try
        {
            var generated = template.Generate(Random.Shared);
            var image = Preview(generated);
            var previous = _preview.Source as Bitmap;
            _preview.Source = image;
            previous?.Dispose();
            _result = generated;
            _copy.IsEnabled = true;
        }
        catch (Exception e) { await DialogService.MessageAsync(this, Language.common_error, e.Message); }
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
