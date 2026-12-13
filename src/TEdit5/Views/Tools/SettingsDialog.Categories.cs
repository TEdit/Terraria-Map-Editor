using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using TEdit.Properties;
using TEdit.Render;
using TEdit.ViewModel;
using TEdit5.ViewModels.Tools;

namespace TEdit5.Views.Tools;

public partial class SettingsDialog
{
    private void BuildCategories(SettingsViewModel vm)
    {
        var sections = new List<(Expander Section, string Category, List<(Control Control, SettingRow Row)> Rows)>();
        foreach (var (name, items) in vm.Categories)
        {
            bool general = name == Language.settings_category_general;
            bool paths = name == Language.settings_category_paths;
            var stack = general ? GeneralOptions : paths ? PathOptions : new StackPanel { Spacing = 8 };
            var section = general ? General : paths ? Paths : new Expander
            {
                Header = name, HorizontalAlignment = HorizontalAlignment.Stretch, Content = stack
            };
            if (!general && !paths)
            {
                var host = items.Any(item => item.Kind == SettingKind.Shortcut) ? Keybindings : OtherOptions;
                host.Children.Add(section);
            }
            var rows = new List<(Control Control, SettingRow Row)>();
            foreach (var item in items)
            {
                var row = BuildRow(item, vm);
                stack.Children.Add(row);
                rows.Add((row, item));
            }
            sections.Add((section, name, rows));
        }

        var manual = new HashSet<Expander>();
        bool searching = false;
        void Refresh()
        {
            bool search = !string.IsNullOrWhiteSpace(vm.Search);
            foreach (var (section, category, rows) in sections)
            {
                if (section != General && section != Paths)
                    section.IsVisible = vm.HasMatches(category);
                foreach (var (control, row) in rows)
                    control.IsVisible = vm.Matches(category, row);
            }
            foreach (var section in sections.Select(item => item.Section).Append(Panels).Append(Experimental).Append(McpSection))
            {
                if (search && !searching && section.IsExpanded) manual.Add(section);
                if (search || searching) section.IsExpanded = search || manual.Contains(section);
            }
            if (!search) manual.Clear();
            searching = search;
        }

        void Changed(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(vm.Search)) Refresh();
        }
        Refresh();
        vm.PropertyChanged += Changed;
        Closed += (_, _) => vm.PropertyChanged -= Changed;
    }

    private Control BuildRow(SettingRow row, SettingsViewModel vm)
    {
        if (row.Shortcut is { } shortcut) return new InputCaptureRow(this, vm.Shortcuts, shortcut);
        var panel = new DockPanel { IsEnabled = row.Layer != null };
        Control editor;
        switch (row.Kind)
        {
            case SettingKind.Toggle:
                editor = new CheckBox();
                if (row.Layer is nameof(vm.Autosave) or nameof(vm.ShowCrashReportPrompt) or nameof(vm.ShowNews)
                    or nameof(vm.FilterVanillaWorldContent) or nameof(vm.FilterTModLoaderWorldContent)
                    or nameof(vm.ShowSplashScreen) or nameof(vm.EnableMica) or nameof(vm.EnableTelemetry))
                    editor.Bind(ToggleButton.IsCheckedProperty, new Binding(row.Layer) { Source = vm, Mode = BindingMode.TwoWay });
                else if (row.Layer != null) editor.Bind(ToggleButton.IsCheckedProperty, LayerBinding());
                break;
            case SettingKind.Slider:
                var (min, max, step) = row.Layer switch
                {
                    nameof(vm.PickerHoldThresholdMs) => (100, 500, 50),
                    nameof(vm.MaxBackups) => (1, 50, 1),
                    nameof(vm.ScriptTimeoutSeconds) => (10, 300, 10),
                    nameof(vm.Layers.SpriteThumbnailSize) => (16, 128, 16),
                    nameof(vm.Layers.FilterDarkenAmount) => (0, 100, 10),
                    nameof(vm.Layers.GridSpacingX) or nameof(vm.Layers.GridSpacingY) =>
                        (WorldGrid.MinSpacing, WorldGrid.MaxSpacing, 1),
                    nameof(vm.Layers.GridOffsetX) or nameof(vm.Layers.GridOffsetY) =>
                        (WorldGrid.MinOffset, WorldGrid.MaxOffset, 1),
                    nameof(vm.Layers.TextureVisibilityZoomLevel) => (3, 10, 1),
                    _ => throw new ArgumentOutOfRangeException(nameof(row))
                };
                var slider = new Slider { Minimum = min, Maximum = max, SmallChange = step, LargeChange = step,
                    TickFrequency = step, IsSnapToTickEnabled = true };
                slider.Bind(Slider.ValueProperty, row.Layer is nameof(vm.PickerHoldThresholdMs) or
                    nameof(vm.MaxBackups) or nameof(vm.ScriptTimeoutSeconds)
                    ? new Binding(row.Layer) { Source = vm, Mode = BindingMode.TwoWay } : LayerBinding());
                Avalonia.Automation.AutomationProperties.SetName(slider, row.Label);
                var value = new TextBlock { MinWidth = 42, TextAlignment = TextAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center };
                value.Bind(TextBlock.TextProperty, new Binding(nameof(slider.Value)) { Source = slider, StringFormat = "{0:0.##}" });
                DockPanel.SetDock(value, Dock.Right);
                return new StackPanel { Spacing = 2, Children =
                {
                    new TextBlock { Text = row.Label, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                    new TextBlock { Text = row.Description, TextWrapping = TextWrapping.Wrap, Opacity = .75 },
                    new DockPanel { Children = { value, slider } }
                } };
            case SettingKind.Choice:
                if (row.Layer == null) editor = new ComboBox { Width = 136 };
                else
                {
                    var type = row.Layer switch
                    {
                        nameof(vm.UpdateMode) => typeof(UpdateMode),
                        nameof(vm.UpdateChannel) => typeof(UpdateChannel),
                        nameof(vm.Layers.FilterMode) => typeof(FilterManager.FilterMode),
                        _ => typeof(PixelMapColorMode)
                    };
                    var options = new ToolOptions { Options = type, Width = 136 };
                    options.Bind(SelectingItemsControl.SelectedItemProperty,
                        row.Layer is nameof(vm.UpdateMode) or nameof(vm.UpdateChannel)
                            ? new Binding(row.Layer) { Source = vm, Mode = BindingMode.TwoWay } : LayerBinding());
                    editor = options;
                }
                break;
            case SettingKind.Path:
                var path = new TextBox
                {
                    PlaceholderText = row.Layer switch
                    {
                        nameof(vm.TerrariaPath) => TEdit.Configuration.TexturePaths.ContentDirectory(),
                        nameof(vm.SteamWorldsPath) => TEdit.DependencyChecker.GetAllSteamCloudWorldPaths().FirstOrDefault().WorldsPath,
                        nameof(vm.SteamWorkshopPath) => TEdit.DependencyChecker.WorkshopRoots().FirstOrDefault(System.IO.Directory.Exists),
                        _ => null
                    }
                };
                path.Bind(TextBox.TextProperty, new Binding(row.Layer!) { Source = vm, Mode = BindingMode.TwoWay });
                var browse = new Button { Content = Language.common_browse, Margin = new Thickness(6, 0, 0, 0) };
                browse.Click += async (_, _) =>
                {
                    try
                    {
                        var folders = await StorageProvider.OpenFolderPickerAsync(new() { Title = row.Label });
                        if (folders.FirstOrDefault()?.TryGetLocalPath() is { } selected)
                            path.SetCurrentValue(TextBox.TextProperty, selected);
                    }
                    catch (Exception error)
                    {
                        await Services.DialogService.MessageAsync(this, Language.common_error, error.Message);
                    }
                };
                Avalonia.Automation.AutomationProperties.SetName(path, row.Label);
                DockPanel.SetDock(browse, Dock.Right);
                return new StackPanel { Spacing = 4, Children =
                {
                    new TextBlock { Text = row.Label, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                    new TextBlock { Text = row.Description, TextWrapping = TextWrapping.Wrap, Opacity = .75 },
                    new DockPanel { Children = { browse, path } }
                } };
            default: throw new ArgumentOutOfRangeException(nameof(row));
        }
        Binding LayerBinding() => new(row.Layer!) { Source = vm.Layers, Mode = BindingMode.TwoWay };
        Avalonia.Automation.AutomationProperties.SetName(editor, row.Label);
        editor.VerticalAlignment = VerticalAlignment.Center;
        editor.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(editor, Dock.Right);
        panel.Children.Add(editor);
        panel.Children.Add(new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = row.Label, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = row.Description, TextWrapping = TextWrapping.Wrap, Opacity = .75,
                    IsVisible = !string.IsNullOrEmpty(row.Description) }
            }
        });
        return panel;
    }
}
