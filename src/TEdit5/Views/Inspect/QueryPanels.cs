using TEdit.Editor.Search;
using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using TEdit.Geometry;
using TEdit.Properties;
using TEdit.ViewModel;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Inspect;
using static TEdit5.Views.Inspect.InspectPanelFactory;

namespace TEdit5.Views.Inspect;

internal static class QueryPanels
{
    private static Button IconButton(string label, string icon)
    {
        var button = Button(label);
        button.Content = Row("Auto,Auto", EditorIcons.Create(icon, 14), Label(label));
        button.Padding = new Thickness(8, 3);
        AutomationProperties.SetName(button, label);
        return button;
    }

    private static Control WithPicker(string title, QueryPickerViewModel picker, StackPanel options, Grid buttons)
    {
        foreach (var button in buttons.Children) button.VerticalAlignment = VerticalAlignment.Stretch;
        var actions = new ScrollViewer { Content = options, AllowAutoHide = false, IsScrollChainingEnabled = false };
        var footer = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        buttons.Margin = new Thickness(0, 5, 0, 0);
        footer.Children.Add(buttons);
        footer.Children.Add(actions);
        var panel = Panel(title, new QueryPicker { DataContext = picker }, bottom: footer);
        // Reserve space for wrapped category tabs, selection actions and at least one result row.
        panel.MinHeight = 264;
        panel.SizeChanged += (_, e) =>
            footer.MaxHeight = Math.Max(92, e.NewSize.Height - (e.NewSize.Width < 300 ? 178 : 148));
        return panel;
    }

    private static TextBlock Summary(QueryPickerViewModel picker)
    {
        var text = Label(Language.find_no_selection);
        void Update() => text.Text = picker.Count == 0 ? Language.find_no_selection :
            string.Format(Language.find_selection_summary, picker.Count);
        void Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(picker.Count)) Update();
        }
        text.AttachedToVisualTree += (_, _) => { picker.PropertyChanged += Changed; Update(); };
        text.DetachedFromVisualTree += (_, _) => picker.PropertyChanged -= Changed;
        return text;
    }

    public static Control Find(DocumentViewModel document)
    {
        var state = document.Inspection;
        var picker = state.FindPicker;
        var distance = new CheckBox { Content = Language.find_calculate_distance };
        var autoZoom = new CheckBox { Content = Language.find_auto_zoom };
        ToolTip.SetTip(autoZoom, Language.find_auto_zoom_tooltip);
        var selection = new CheckBox { Content = Language.statusbar_selection_label };
        var search = IconButton(Language.find_search_world, "Search20");
        search.Background = SolidColorBrush.Parse("#5CCA5C");
        search.Foreground = Brushes.Black;
        search.MinHeight = 32;
        var clear = IconButton(Language.common_clear, "Dismiss20");
        var summary = Label("");
        summary.TextAlignment = TextAlignment.Center;
        var results = new ListBox
        {
            Padding = new Thickness(0),
            ItemTemplate = new FuncDataTemplate<WorldMatch>((match, _) =>
            {
                if (match == null) return null;
                var text = RowLabel(match.ToString());
                if (match.Choice is not { HasPreview: true } choice) return text;
                return Row("Auto,*", new TilePreview { Width = 22, Height = 22, Kind = choice.PreviewKind,
                    Id = choice.Id, U = choice.U, V = choice.V }, text);
            })
        };
        ScrollViewer.SetIsScrollChainingEnabled(results, false);
        CompactListScroll.Attach(results, 28);
        var prev = Button(Language.find_prev);
        var next = Button(Language.find_next);
        prev.MinWidth = next.MinWidth = 52;
        var edit = Button(Language.common_edit);
        var focus = Button(Language.nbt_zoom_to_tile_tooltip);
        focus.Content = EditorIcons.Create("ZoomIn20", 15);
        AutomationProperties.SetName(focus, Language.nbt_zoom_to_tile_tooltip);
        ToolTip.SetTip(focus, Language.nbt_zoom_to_tile_tooltip);

        void Update()
        {
            summary.Text = state.Results.Summary(results.SelectedIndex);
            prev.IsEnabled = next.IsEnabled = state.Results.Rows.Count > 1;
            edit.IsVisible = state.CurrentResult?.Source != null;
            focus.IsVisible = document.CanFocus && state.CurrentResult != null;
        }

        void Show(SearchResults data, WorldMatch? selected = null)
        {
            state.CurrentResult = null;
            results.ItemsSource = data.Rows;
            if (selected != null) results.SelectedItem = selected;
            else results.SelectedIndex = data.Rows.Count > 0 ? 0 : -1;
            Update();
        }

        void Focus()
        {
            if (document.CanFocus && state.CurrentResult is { } current)
            {
                if (autoZoom.IsChecked == true)
                    document.Zoom = Math.Clamp(Math.Max(100, document.Zoom), document.MinZoom, document.MaxZoom);
                document.RequestFocus(current.X, current.Y);
            }
        }

        void Move(int delta)
        {
            int count = state.Results.Rows.Count;
            if (count == 0) return;
            results.SelectedIndex = (results.SelectedIndex + delta + count) % count;
            results.ScrollIntoView(results.SelectedIndex);
        }

        prev.Click += (_, _) => Move(-1);
        next.Click += (_, _) => Move(1);
        focus.Click += (_, _) => Focus();
        results.SelectionChanged += (_, _) =>
        {
            state.CurrentResult = results.SelectedItem as WorldMatch;
            Update();
            Focus();
        };
        edit.Click += (_, _) =>
        {
            if (state.CurrentResult?.Source is not { } source) return;
            state.OpenObject(source);
            document.OpenPanel(SidebarTab.SpecialTiles);
        };
        search.Click += async (_, _) =>
        {
            if (picker.Count == 0 || (selection.IsChecked == true && !document.Selection.IsActive))
            {
                summary.Text = Language.find_no_selection;
                return;
            }
            using var operation = document.TryBeginOperation(Language.find_search_world);
            if (operation == null) return;
            try
            {
                var query = picker.Snapshot();
                bool sort = distance.IsChecked == true;
                RectangleInt32? area = selection.IsChecked == true ? document.Selection.SelectionArea : null;
                var shape = area.HasValue ? document.Selection.Shape : null;
                var results = await Task.Run(() => query.Find(document.World, sort, area, shape));
                if (query.ForContentVersion() == query) state.Results = results;
            }
            catch (Exception error) { summary.Text = error.Message; }
        };
        clear.Click += (_, _) =>
        {
            picker.Clear();
            state.Results = new([], 0);
        };

        // Scripts and version changes can invalidate a search even while the panel is detached.
        void OnResultsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(state.Results)) Show(state.Results);
        }
        results.AttachedToVisualTree += (_, _) =>
        {
            state.PropertyChanged += OnResultsChanged;
            if (!ReferenceEquals(results.ItemsSource, state.Results.Rows))
                Show(state.Results, state.CurrentResult);
            else if (state.CurrentResult != null && !ReferenceEquals(results.SelectedItem, state.CurrentResult))
                results.SelectedItem = state.CurrentResult;
        };
        results.DetachedFromVisualTree += (_, _) => state.PropertyChanged -= OnResultsChanged;
        // Keep both lists in separate bounded rows. Scrolling to the first hit
        // must never move the options, navigation or search buttons offscreen.
        var title = Label(Language.sidebar_find_title);
        title.Classes.Add("heading");
        var choices = new QueryPicker { DataContext = picker };
        var commands = Row("*,Auto,Auto,Auto", search, clear, focus, edit);
        var panel = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,2*,Auto,Auto,Auto,*"),
            RowSpacing = 3, Margin = new Thickness(6), MinHeight = 264,
            Children =
            {
                Row("*,Auto", title, Summary(picker)),
                choices,
                new WrapPanel { ItemSpacing = 5, Children = { distance, autoZoom, selection } },
                commands,
                Row("Auto,*,Auto", prev, summary, next),
                results
            }
        };
        panel.RowDefinitions[1].MinHeight = 94;
        panel.RowDefinitions[5].MinHeight = 32;
        panel.RowDefinitions[5].MaxHeight = 150;
        for (int i = 0; i < panel.Children.Count; i++) Grid.SetRow(panel.Children[i], i);
        var clearLabel = clear.Content;
        ToolTip.SetTip(clear, Language.common_clear);
        ToolTip.SetTip(edit, Language.common_edit);
        AutomationProperties.SetName(edit, Language.common_edit);
        bool? compactButtons = null;
        panel.SizeChanged += (_, args) =>
        {
            bool narrow = args.NewSize.Width < 320;
            choices.UseCompactHeader(narrow && args.NewSize.Height < 360);
            if (compactButtons == narrow) return;
            compactButtons = narrow;
            commands.ColumnSpacing = narrow ? 3 : 6;
            search.Padding = new Thickness(narrow ? 4 : 8, 3);
            clear.Content = narrow ? EditorIcons.Create("Dismiss20", 14) : clearLabel;
            edit.Content = narrow ? EditorIcons.Create("Edit24", 14) : Language.common_edit;
        };
        return panel;
    }

    internal static Grid ColorChooser(TextBox hex)
    {
        var swatch = new Border { Width = 34, Height = 18 };
        var pick = new Button { Content = swatch, Padding = new Thickness(4) };
        ToolTip.SetTip(pick, Language.menu_filter_custom_tooltip);
        AutomationProperties.SetName(pick, Language.menu_filter_custom_tooltip);
        var panel = new StackPanel { Width = 240, Spacing = 4 };
        pick.Flyout = new Flyout { Content = panel };

        Slider Channel(string label)
        {
            var slider = new Slider { Maximum = 255, TickFrequency = 1, IsSnapToTickEnabled = true };
            AutomationProperties.SetName(slider, label);
            panel.Children.Add(Row("90,*", Label(label), slider));
            return slider;
        }
        var red = Channel(Language.player_stats_team_red);
        var green = Channel(Language.player_stats_team_green);
        var blue = Channel(Language.player_stats_team_blue);
        byte alpha = 255;
        bool syncing = false;
        void ReadColor()
        {
            if (!Color.TryParse(hex.Text, out var color)) return;
            syncing = true;
            alpha = color.A;
            red.Value = color.R;
            green.Value = color.G;
            blue.Value = color.B;
            swatch.Background = new SolidColorBrush(color);
            syncing = false;
        }
        foreach (var channel in new[] { red, green, blue })
            channel.ValueChanged += (_, _) =>
            {
                if (syncing) return;
                var color = Color.FromArgb(alpha, (byte)red.Value, (byte)green.Value, (byte)blue.Value);
                hex.Text = $"#{color.ToUInt32():X8}";
            };
        hex.TextChanged += (_, _) => ReadColor();
        ReadColor();
        return Row("Auto,*", pick, hex);
    }

    public static Control Filter(DocumentViewModel document)
    {
        var state = document.Inspection;
        var picker = state.FilterPicker;
        var hide = new CheckBox { Content = Language.menu_filter_hide,
            IsChecked = document.Layers.FilterMode == TEdit.ViewModel.FilterManager.FilterMode.Hide };
        var darken = new Slider { Maximum = 100, Value = document.Layers.FilterDarkenAmount };
        void OnSettingsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(document.Layers.FilterMode))
                hide.IsChecked = document.Layers.FilterMode == TEdit.ViewModel.FilterManager.FilterMode.Hide;
            if (args.PropertyName == nameof(document.Layers.FilterDarkenAmount))
                darken.Value = document.Layers.FilterDarkenAmount;
        }
        var desaturate = new Slider { Maximum = 100, Value = (state.Filter?.Desaturate ?? 0.75) * 100 };
        var clipboard = new CheckBox { Content = Language.menu_filter_filterclipboard, IsChecked = state.Filter?.FilterClipboard ?? false };
        var background = new ComboBox
        {
            ItemsSource = new[] { Language.menu_filter_normal, Language.menu_filter_transparent, Language.menu_filter_custom },
            SelectedIndex = (int)(state.Filter?.Background ?? FilterBackground.Normal), HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var color = new TextBox { Text = $"#{state.Filter?.BackgroundArgb ?? Colors.Lime.ToUInt32():X8}" };
        var chooser = ColorChooser(color);
        chooser.IsVisible = background.SelectedIndex == (int)FilterBackground.Custom;
        ToolTip.SetTip(color, Language.menu_filter_custom_tooltip);
        var enabled = new CheckBox { Content = Language.common_enabled, IsChecked = state.IsFilterEnabled };
        var clear = IconButton(Language.common_clear, "Dismiss20");
        var apply = Button(Language.menu_filter_apply);
        apply.Background = SolidColorBrush.Parse("#5CCA5C");
        apply.Foreground = Brushes.Black;
        var status = Label("");

        hide.IsCheckedChanged += (_, _) => darken.IsEnabled = desaturate.IsEnabled = hide.IsChecked != true;
        darken.IsEnabled = desaturate.IsEnabled = hide.IsChecked != true;
        background.SelectionChanged += (_, _) => chooser.IsVisible = background.SelectedIndex == (int)FilterBackground.Custom;
        enabled.IsCheckedChanged += (_, _) => state.IsFilterEnabled = enabled.IsChecked == true;
        clear.Click += (_, _) =>
        {
            picker.Clear();
            enabled.IsChecked = false;
            state.Filter = null;
            status.Text = "";
        };
        apply.Click += async (_, _) =>
        {
            if (picker.Count == 0)
            {
                status.Text = Language.find_no_selection;
                return;
            }
            var custom = Colors.Lime;
            if (chooser.IsVisible && !Color.TryParse(color.Text, out custom))
            {
                status.Text = string.Format(Language.plugin_pixelart_error_color_filter_invalid, color.Text);
                return;
            }
            using var operation = document.TryBeginOperation(Language.menu_filter);
            if (operation == null) return;
            try
            {
                var options = new FilterOptions(picker.Snapshot(), hide.IsChecked == true, darken.Value / 100,
                    desaturate.Value / 100, (FilterBackground)background.SelectedIndex, custom.ToUInt32(), clipboard.IsChecked == true);
                var count = await Task.Run(() => options.Query.CountMatches(document.World));
                if (options.Query.ForContentVersion() != options.Query) return;
                document.Layers.FilterMode = options.Hide ? FilterManager.FilterMode.Hide : FilterManager.FilterMode.Darken;
                document.Layers.FilterDarkenAmount = (int)Math.Round(options.Darken * 100);
                state.Filter = options;
                enabled.IsChecked = true;
                status.Text = string.Format(Language.find_selected_tiles, count);
            }
            catch (Exception error) { status.Text = error.Message; }
        };

        var controls = new StackPanel
        {
            Spacing = 5,
            Children =
            {
                Summary(picker), hide,
                Row("115,*", Label(Language.menu_filter_darken), darken),
                Row("115,*", Label(Language.menu_filter_desaturate_label), desaturate),
                Row("115,*", Label(Language.menu_filter_backgroundmode), background), chooser,
                new WrapPanel { ItemSpacing = 6, Children = { clipboard, enabled } },
                status
            }
        };
        var panel = WithPicker(Language.menu_filter, picker, controls, Row("*,*", clear, apply));
        void OnFilterChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(state.Filter)) status.Text = "";
            if (args.PropertyName == nameof(state.IsFilterEnabled)) enabled.IsChecked = state.IsFilterEnabled;
        }
        panel.AttachedToVisualTree += (_, _) =>
        {
            document.Layers.PropertyChanged += OnSettingsChanged;
            state.PropertyChanged += OnFilterChanged;
            enabled.IsChecked = state.IsFilterEnabled;
        };
        panel.DetachedFromVisualTree += (_, _) =>
        {
            document.Layers.PropertyChanged -= OnSettingsChanged;
            state.PropertyChanged -= OnFilterChanged;
        };
        return panel;
    }
}
