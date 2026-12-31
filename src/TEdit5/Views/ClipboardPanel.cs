using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using TEdit.Editor.Clipboard;
using TEdit.Editor.Session;
using TEdit.Geometry;
using TEdit.Properties;
using TEdit5.Services;
using TEdit5.ViewModels;

namespace TEdit5.Views;

internal sealed class ClipboardPanel : DockPanel
{
    private readonly DocumentViewModel _document;
    private readonly ListBox _items = new() { Background = Brushes.Transparent };
    private static FilePickerFileType Schematic => new(Language.tool_clipboard_importschematic) { Patterns = ["*.TEditSch", "*.teditsch"] };

    public ClipboardPanel(DocumentViewModel document)
    {
        _document = document;
        Margin = new Thickness(8);
        _items.ItemsSource = document.Schematics;
        _items.Bind(ListBox.SelectedItemProperty, new Binding(nameof(document.SelectedSchematic))
            { Source = document, Mode = BindingMode.TwoWay });
        _items.ItemTemplate = new FuncDataTemplate<ClipboardBuffer>((item, _) => item == null ? null : Row(item));

        var empty = Inspect.InspectPanelFactory.Button(Language.tool_clipboard_empty, document.Schematics.Clear);
        var import = Inspect.InspectPanelFactory.Button(Language.bestiary_load, async () => await TransferAsync(null));
        ToolTip.SetTip(import, Language.tool_clipboard_importschematic);
        var instant = new ToggleSwitch { OnContent = Language.tool_clipboard_instant_paste,
            OffContent = Language.tool_clipboard_instant_paste, HorizontalAlignment = HorizontalAlignment.Center };
        instant.Bind(ToggleSwitch.IsCheckedProperty, new Binding(nameof(document.ToolSelection.InstantPaste))
            { Source = document.ToolSelection, Mode = BindingMode.TwoWay });
        ToolTip.SetTip(instant, Language.tool_clipboard_instant_paste_tooltip);

        var options = new Tools.PasteOptionsView { DataContext = document.PasteOptions };
        var popup = new Flyout { Content = new Tools.PasteOptionsView { DataContext = document.PasteOptions, Width = 340 } };
        var compact = new Button { Content = EditorIcons.Create("Settings20", 16), Flyout = popup };
        var label = $"{Language.menu_edit_paste} · {Language.menu_help_settings}";
        ToolTip.SetTip(compact, label);
        AutomationProperties.SetName(compact, label);
        var header = new StackPanel { Spacing = 4, Margin = new Thickness(0, 0, 0, 4), Children = {
            new TextBlock { Text = Language.editor_tabs_clipboard, Classes = { "heading" } },
            Inspect.InspectPanelFactory.Row("*,*", empty, import),
            Inspect.InspectPanelFactory.Row("*,Auto", instant, compact), options } };
        // Keep all options inline unless they would crowd out the active schematic.
        // The list retains its virtualized viewport and is the only scroll region.
        void UpdateLayoutMode()
        {
            bool usePopup = _items.ItemCount > 0 && Bounds.Height < 370;
            if (!usePopup) popup.Hide();
            compact.IsVisible = usePopup;
            options.IsVisible = !usePopup;
        }
        SizeChanged += (_, _) => UpdateLayoutMode();
        _items.PropertyChanged += (_, e) =>
        {
            if (e.Property == ItemsControl.ItemCountProperty) UpdateLayoutMode();
        };
        UpdateLayoutMode();
        SetDock(header, Dock.Top);
        Children.Add(header);
        Children.Add(_items);
    }

    internal static ClipboardBuffer CopySelection(DocumentViewModel document, bool cut = false) =>
        CopySelection(document, document.Selection.SelectionArea, document.Selection.Region, cut);

    internal static ClipboardBuffer CopySelection(DocumentViewModel document, RectangleInt32 area, TEdit.Editor.SelectionRegion region, bool cut = false)
    {
        // Scripts supply their own in-progress selection. Read the immutable filter on the
        // dispatcher and leave the potentially large copy on the caller's thread.
        var query = Dispatcher.UIThread.Invoke(() =>
            document.Inspection is { IsFilterEnabled: true, Filter: { FilterClipboard: true, Query: { HasClipboardCriteria: true } filter } }
                ? filter : null);
        return document.Session.CopySelection(area, query == null ? null : new ClipboardFilter(
            query.ExcludeWall, query.ExcludeLiquid, query.ExcludeWire, query.ExcludeTile), region, cut);
    }

    private Control Row(ClipboardBuffer item)
    {
        var buttons = new UniformGrid { Columns = 3, Rows = 2, VerticalAlignment = VerticalAlignment.Center };
        void Add(string label, string icon, Action action)
        {
            var button = new Button
            {
                Content = EditorIcons.Create(icon, 17), HorizontalAlignment = HorizontalAlignment.Stretch,
                Margin = new Thickness(2), Padding = new Thickness(5), MinHeight = 32
            };
            ToolTip.SetTip(button, label);
            AutomationProperties.SetName(button, label);
            button.Click += (_, _) =>
            {
                _items.SelectedItem = item;
                action();
            };
            buttons.Children.Add(button);
        }

        void Transform(Func<ClipboardBuffer, ClipboardBuffer> transform)
        {
            int index = _items.SelectedIndex;
            if (index < 0) return;
            var next = transform(item);
            next.Name = item.Name;
            _document.Schematics[index] = next;
            _items.SelectedItem = next;
        }

        Add(Language.tool_clipboard_paste, "ClipboardPaste20", _document.StartPaste);
        Add(Language.tool_clipboard_export, "Save20", async () => await TransferAsync(item));
        Add(Language.tool_clipboard_remove, "Delete20", () => _document.Schematics.Remove(item));
        Add(Language.tool_clipboard_rotate, "RotateRight20", () => Transform(b => b.Rotate()));
        Add(Language.tool_clipboard_flipx, "FlipHorizontal20", () => Transform(b => b.FlipX()));
        Add(Language.tool_clipboard_flipy, "FlipVertical20", () => Transform(b => b.FlipY()));

        var name = new TextBlock { Text = item.Name, TextTrimming = TextTrimming.CharacterEllipsis };
        ToolTip.SetTip(name, item.Name);
        var title = new DockPanel();
        if (item.Materials?.Resolve(_document.World.TwldData) is { Missing: true } mapping)
        {
            var message = mapping.MissingMaterials ? Language.tool_clipboard_missing_mods : Language.tool_clipboard_missing_items;
            if (mapping.MissingMaterials && mapping.MissingItems)
                message += Environment.NewLine + Language.tool_clipboard_missing_items;
            var warning = EditorIcons.Create("Warning20", 16);
            warning.Foreground = Brushes.Orange;
            warning.Margin = new Thickness(0, 0, 4, 0);
            ToolTip.SetTip(warning, message);
            AutomationProperties.SetName(warning, message);
            DockPanel.SetDock(warning, Dock.Left);
            title.Children.Add(warning);
        }
        title.Children.Add(name);
        return new StackPanel { Spacing = 4, Margin = new Thickness(0, 2, 6, 2), Children =
        {
            Inspect.InspectPanelFactory.Row("*,Auto", title, new TextBlock { Text = $"{item.Size.X} × {item.Size.Y}" }),
            Inspect.InspectPanelFactory.Row("*,120", new SchematicPreview(), buttons)
        } };
    }

    internal async Task ImportAsync(IEnumerable<string> paths, Func<string, Task> report)
    {
        using var operation = _document.TryBeginOperation(Language.dialog_import_schematic);
        if (operation == null) return;
        // Keep the file's original material IDs. Resolve them against each destination at paste time.
        foreach (var path in paths)
        {
            try
            {
                var item = await Task.Run(() => ClipboardBuffer.Load(path));
                if (item == null) throw new InvalidDataException();
                item.Name = Path.GetFileNameWithoutExtension(path);
                _document.Schematics.Add(item);
                _items.SelectedItem = item;
            }
            catch (Exception error) { await report($"{Path.GetFileName(path)}{Environment.NewLine}{error.Message}"); }
        }
    }

    private async Task TransferAsync(ClipboardBuffer? item)
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return;
        try
        {
            if (item == null)
            {
                var files = await storage.OpenFilePickerAsync(new()
                {
                    Title = Language.dialog_import_schematic, FileTypeFilter = [Schematic], AllowMultiple = true
                });
                if (files.Count == 0) return;
                await ImportAsync(files.Select(f => f.TryGetLocalPath()).OfType<string>(),
                    message => DialogService.MessageAsync(this, Language.common_error, message));
            }
            else
            {
                var file = await storage.SaveFilePickerAsync(new()
                {
                    Title = Language.dialog_export_schematic, DefaultExtension = "TEditSch",
                    SuggestedFileName = item.Name, FileTypeChoices = [Schematic]
                });
                if (file?.TryGetLocalPath() is not { } path) return;
                using var operation = _document.TryBeginOperation(Language.dialog_export_schematic);
                if (operation != null) await Task.Run(() => item.Save(path, _document.World.Version, _document.World.TwldData));
            }
        }
        catch (Exception e) { await DialogService.MessageAsync(this, Language.common_error, e.Message); }
    }
}
