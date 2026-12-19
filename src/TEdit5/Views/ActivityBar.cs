using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using TEdit.Properties;
using TEdit.ViewModel;
using TEdit5.ViewModels;
using TEdit5.Views.Inspect;
using TEdit5.Views.Tools;
using TEdit5.Views.WorldPanels;

namespace TEdit5.Views;

public sealed partial class ActivityBar : DockPanel
{
    private readonly StackPanel _rail = new() { Width = 48, Background = Brush.Parse("#2D2D2D") };
    private readonly ContentControl _panel = new()
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch
    };
    private readonly ScrollViewer _overflow = new()
    {
        AllowAutoHide = false,
        IsScrollChainingEnabled = false,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
        VerticalContentAlignment = VerticalAlignment.Stretch
    };
    private readonly Dictionary<SidebarTab, Control> _panels = [];
    private DocumentViewModel? _document;
    private Player.PlayerEditorPanel? _player;
    private IScriptPanel? _scripts;
    partial void CreateScriptPanel(ref IScriptPanel? panel);
    internal bool HasUnsavedChanges => _player?.IsModified == true || _scripts?.IsModified == true;

    internal async Task<bool> ConfirmDiscardAsync(Window owner) =>
        (_player == null || await _player.ConfirmDiscardAsync(owner)) &&
        (_scripts == null || await _scripts.ConfirmDiscardAsync(owner));

    private SidebarViewModel? _model;
    private int _slots;
    private int _itemHeight = 48;

    internal void SetIdle(bool idle)
    {
        _rail.IsEnabled = idle;
        _overflow.IsEnabled = idle ||
            (_panel.Content is IScriptPanel && _document?.Operation == Language.history_script);
    }

    public ActivityBar()
    {
        Background = Brush.Parse("#181818");
        SetDock(_rail, Dock.Right);
        Children.Add(_rail);
        _overflow.Content = _panel;
        Children.Add(_overflow);
        _overflow.SizeChanged += (_, _) => FitPanel();
        DataContextChanged += (_, _) =>
        {
            if (_model != null) _model.Changed -= Refresh;
            _model = DataContext as SidebarViewModel;
            if (_model != null) _model.Changed += Refresh;
            Refresh();
        };
        SizeChanged += (_, e) =>
        {
            int height = TopLevel.GetTopLevel(this)?.Bounds.Height <= 1080 ? 36 : 48;
            int slots = Math.Max(0, (int)e.NewSize.Height / height - 1);
            if (_slots == slots && _itemHeight == height)
            {
                if (_rail.Children.Count > 0) AlignPicker(_rail.Children[^1]);
                return;
            }
            _slots = slots;
            _itemHeight = height;
            BuildRail();
        };
    }

    private void FitPanel()
    {
        // Keep both panes usable at small heights without unconstraining virtualized lists.
        double minimum = _panel.Content is Control child
            ? Math.Max(240, child.MinHeight + child.Margin.Top + child.Margin.Bottom) : 240;
        bool shortPanel = _overflow.Bounds.Height < minimum;
        _panel.Height = shortPanel ? minimum : double.NaN;
        _overflow.VerticalScrollBarVisibility = shortPanel ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
    }

    private static string Label(string key) => Language.ResourceManager.GetString(key, Language.Culture)!;
    private static string Icon(SidebarDefinition panel) => panel.GeometryKey ?? "Filled" + panel.Symbol;
    private static IBrush Tint(SidebarDefinition d) => new SolidColorBrush(Color.FromRgb(d.Color.R, d.Color.G, d.Color.B));

    private static Button ActionButton(string label, object content, Action click)
    {
        var button = new Button { Content = content };
        ToolTip.SetTip(button, label);
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => click();
        return button;
    }

    private Button RailButton(string label, string icon, Action click, bool selected = false, string? caption = null)
    {
        var symbol = EditorIcons.Create(icon, _itemHeight == 36 ? 18 : 24);
        var button = ActionButton(label, caption == null ? symbol : new StackPanel
        {
            Spacing = 2,
            Children = { symbol, new TextBlock { Text = caption, FontSize = 9, Foreground = Brush.Parse("#CCC"),
                MaxWidth = 43, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center } }
        }, click);
        button.Classes.Add("rail");
        if (selected) button.Classes.Add("selected");
        button.Width = 48;
        button.Height = _itemHeight;
        return button;
    }

    private void BuildRail()
    {
        _rail.Children.Clear();
        if (_model is not { } model) return;
        var items = model.Shortcuts.ToArray();
        int fit = items.Length <= _slots ? items.Length : Math.Max(0, _slots - 1);
        foreach (var d in items.Take(fit))
        {
            var button = RailButton(Label(d.NameKey), Icon(d), () => model.Click(d.Id),
                !model.Picking && !model.IsCollapsed && d.Id == model.Selected, Label(d.ShortNameKey ?? d.NameKey));
            button.Foreground = Tint(d);
            button.ContextMenu = new ContextMenu { ItemsSource = ReorderItems(model, d) };
            _rail.Children.Add(button);
        }
        if (fit < items.Length)
        {
            var menu = new ContextMenu();
            foreach (var d in items.Skip(fit))
            {
                var item = new MenuItem { Header = Label(d.NameKey), Foreground = Tint(d),
                    Icon = EditorIcons.Create(Icon(d), 16) };
                item.Click += (_, _) => model.Open(d.Id);
                menu.Items.Add(item);
            }
            var more = RailButton(Language.overflow_more_panels, "MoreVertical20", () => { });
            more.Click += (_, _) => menu.Open(more);
            _rail.Children.Add(more);
        }
        var picker = RailButton(Label("sidebar_panels_title"), "PanelRight20", model.TogglePicker, model.Picking, Label("sidebar_panels_title"));
        _rail.Children.Add(picker);
        AlignPicker(picker);
    }

    private void AlignPicker(Control picker) =>
        picker.Margin = new Thickness(0, Math.Max(0, Bounds.Height - _rail.Children.Count * _itemHeight), 0, 0);

    private static MenuItem[] ReorderItems(SidebarViewModel model, SidebarDefinition d)
    {
        var index = model.Panels.ToList().IndexOf(d);
        var up = new MenuItem { Header = Label("sidebar_move_panel_up"), IsEnabled = index > 0 };
        var down = new MenuItem { Header = Label("sidebar_move_panel_down"), IsEnabled = index < SidebarDefinition.DefaultOrder.Count - 1 };
        up.Click += (_, _) => model.Move(d.Id, index - 1);
        down.Click += (_, _) => model.Move(d.Id, index + 1);
        return [up, down];
    }

    public static Control Picker(SidebarViewModel model, bool allowOpen = true)
    {
        var list = new StackPanel { Margin = new Thickness(8), Spacing = 3 };
        var reset = ActionButton(Label("sidebar_reset_panel_order"), Label("sidebar_reset_panel_order"), model.Reset);
        var header = new DockPanel();
        header.Children.Add(reset);
        header.Children.Add(new TextBlock { Text = Label("sidebar_show_on_rail"), Opacity = .75,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center });
        list.Children.Add(header);
        string? group = null;
        var panels = model.Panels.ToList();
        foreach (var d in panels)
        {
            if (!model.Available(d.Id) && d.Id != SidebarTab.NbtExplorer) continue;
            if (group != d.GroupKey)
            {
                group = d.GroupKey;
                list.Children.Add(new TextBlock { Text = Label(group), Foreground = Tint(d), Margin = new Thickness(0, 6, 0, 2) });
            }
            var index = panels.IndexOf(d);
            var row = new DockPanel();
            var check = new ToggleSwitch { IsChecked = !model.Preferences.Hidden.Contains(d.Id),
                IsVisible = SidebarDefinition.CanHide(d.Id), OnContent = null, OffContent = null,
                MinHeight = 24, MinWidth = 0, Padding = new Thickness(0) };
            ToolTip.SetTip(check, Label("sidebar_show_on_rail"));
            AutomationProperties.SetName(check, Label("sidebar_show_on_rail") + " " + Label(d.NameKey));
            check.Click += (_, _) => model.Show(d.Id, check.IsChecked == true);
            var switchSlot = new Border { Width = 50, Padding = new Thickness(8, 0, 0, 0), Child = check };
            SetDock(switchSlot, Dock.Right);
            row.Children.Add(switchSlot);
            var down = ActionButton(Label("sidebar_move_panel_down"), EditorIcons.Create("ArrowDown20", 14), () => model.Move(d.Id, index + 1));
            var up = ActionButton(Label("sidebar_move_panel_up"), EditorIcons.Create("ArrowUp20", 14), () => model.Move(d.Id, index - 1));
            up.IsEnabled = index > 0;
            down.IsEnabled = index < panels.Count - 1;
            up.Width = down.Width = 24;
            up.Padding = down.Padding = new Thickness(3);
            up.Margin = new Thickness(0, 0, 3, 0);
            SetDock(down, Dock.Right);
            SetDock(up, Dock.Right);
            row.Children.Add(down);
            row.Children.Add(up);
            var icon = EditorIcons.Create(Icon(d), 16);
            icon.Foreground = Tint(d);
            icon.Margin = new Thickness(0, 0, 5, 0);
            row.Children.Add(icon);
            var open = ActionButton(Label(d.NameKey), new TextBlock { Text = Label(d.NameKey),
                TextWrapping = TextWrapping.Wrap }, () => model.Open(d.Id));
            open.Classes.Add("panelLink");
            open.HorizontalAlignment = HorizontalAlignment.Stretch;
            open.IsEnabled = model.Available(d.Id);
            row.Children.Add(allowOpen ? open : new TextBlock { Text = Label(d.NameKey),
                VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
            list.Children.Add(row);
        }
        return new ScrollViewer { Content = list };
    }

    private void Refresh()
    {
        BuildRail();
        if (_model is not { } model) return;
        if (model.Document != _document)
        {
            _panels.Clear();
            _document = model.Document;
        }
        var previous = _panel.Content;
        _overflow.IsVisible = !model.IsCollapsed;
        if (model.Picking) _panel.Content = Picker(model);
        else if (model.Selected == SidebarTab.Scripting)
        {
            if (_scripts == null) CreateScriptPanel(ref _scripts);
            _panel.Content = _scripts;
        }
        else if (model.Selected == SidebarTab.PlayerEditor) _panel.Content = _player ??= new();
        else if (_document == null) _panel.Content = new TextBlock
        {
            Text = Language.find_no_world_loaded, Margin = new Thickness(10), TextWrapping = TextWrapping.Wrap
        };
        else if (!model.IsCollapsed)
        {
            if (!_panels.TryGetValue(model.Selected, out var view))
                _panels[model.Selected] = view = CreatePanel(model.Selected, _document);
            _panel.Content = view;
        }
        else if (_panel.Content is ObjectEditor) _panel.Content = null;
        if (!ReferenceEquals(previous, _panel.Content))
        {
            _overflow.Offset = default;
            FitPanel();
        }
        if (_scripts != null)
        {
            _scripts.Shell = TopLevel.GetTopLevel(this)?.DataContext as MainWindowViewModel;
            _scripts.Document = model.Document;
            _scripts.WorldFolder = model.Preferences.WorldFolder;
            _scripts.TimeoutSeconds = Math.Clamp(model.Preferences.ScriptTimeoutSeconds, 10, 300);
        }
    }

    internal static Control CreatePanel(SidebarTab id, DocumentViewModel doc) => id switch
    {
        SidebarTab.WorldProperties or SidebarTab.Npc or SidebarTab.Creative or SidebarTab.Bestiary or SidebarTab.Banners
            => WorldPanelFactory.Create(id, doc),
        SidebarTab.Palette => new PaletteView { DataContext = doc.ToolSelection },
        SidebarTab.Clipboard => new ClipboardPanel(doc),
        SidebarTab.History => new HistoryPanel(doc),
        _ => InspectPanelFactory.Create(id, doc)
    };
}

internal interface IScriptPanel
{
    bool IsModified { get; }
    MainWindowViewModel? Shell { set; }
    DocumentViewModel? Document { set; }
    string? WorldFolder { set; }
    int TimeoutSeconds { set; }
    Task<bool> ConfirmDiscardAsync(Window owner);
}
