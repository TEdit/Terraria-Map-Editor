using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using TEdit.Configuration;
using TEdit.Properties;
using Wpf.Ui.Controls;
using IconGeometry = System.Windows.Media.Geometry;

namespace TEdit.ViewModel;

public sealed class SidebarPanel : INotifyPropertyChanged
{
    private readonly string _nameKey;
    private readonly string _shortNameKey;
    private readonly string _geometryKey;
    private string _groupNameKey;

    public SidebarTab Id { get; }
    public string Name => Text(_nameKey);
    public string ShortName => Text(_shortNameKey ?? _nameKey);
    public SymbolRegular Symbol { get; }
    public IconGeometry Geometry => _geometryKey == null ? null : Application.Current?.TryFindResource(_geometryKey) as IconGeometry;
    public Brush Color { get; private set; }
    public int Position => OrderedPanels.IndexOf(this);
    public bool CanMoveUp => Position > 0;
    public bool CanMoveDown => Position < OrderedPanels.Count - 1;
    public string GroupHeading => Position == 0 || OrderedPanels[Position - 1]._groupNameKey != _groupNameKey
        ? Text(_groupNameKey)
        : null;
    public bool CanHide => UserSettings.CanHideSidebarPanel(Id);
    public bool ShowOnRail
    {
        get => UserSettingsService.Current.IsSidebarPanelVisible(Id);
        set => UserSettingsService.Current.SetSidebarPanelVisible(Id, value);
    }

    public event PropertyChangedEventHandler PropertyChanged;

    private SidebarPanel(SidebarTab id, string nameKey, SymbolRegular symbol = SymbolRegular.Empty,
        string shortNameKey = null, string geometryKey = null)
    {
        Id = id;
        _nameKey = nameKey;
        _shortNameKey = shortNameKey;
        _geometryKey = geometryKey;
        Symbol = symbol;
        if (CanHide)
        {
            PropertyChangedEventManager.AddHandler(UserSettingsService.Current, OnVisibilityChanged,
                nameof(UserSettings.HiddenSidebarPanels));
        }
    }

    private void OnVisibilityChanged(object sender, PropertyChangedEventArgs e) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShowOnRail)));

    public static string PanelsTitle => Text("sidebar_panels_title");
    public static string ShowOnRailTitle => Text("sidebar_show_on_rail");
    public static string MoveUpTitle => Text("sidebar_move_panel_up");
    public static string MoveDownTitle => Text("sidebar_move_panel_down");
    public static string ResetOrderTitle => Text("sidebar_reset_panel_order");

    private static string Text(string key) => Language.ResourceManager.GetString(key);

    private static readonly SidebarPanel[] DefaultOrder =
    [
        .. Group("sidebar_group_world", 0xAA, 0xCD, 0xFA,
            new SidebarPanel(SidebarTab.WorldProperties, "editor_tabs_worldproperties", SymbolRegular.Globe20, "sidebar_group_world")),
        .. Group("sidebar_group_edit", 0xFF, 0xCB, 0x91,
            new(SidebarTab.Palette, "sidebar_palette_tooltip", SymbolRegular.PaintBrush20),
            new(SidebarTab.SpecialTiles, "editor_tabs_special", shortNameKey: "sidebar_short_tiles", geometryKey: "ChestIconGeometry"),
            new(SidebarTab.Sprites, "editor_tabs_sprites", SymbolRegular.Couch20),
            new(SidebarTab.Clipboard, "editor_tabs_clipboard", SymbolRegular.Clipboard20),
            new(SidebarTab.History, "history_title", SymbolRegular.History20, "sidebar_short_history")),
        .. Group("sidebar_group_inspect", 0xF5, 0xAF, 0xC5,
            new(SidebarTab.Find, "sidebar_find_tooltip", SymbolRegular.Search20),
            new(SidebarTab.Filter, "sidebar_filter_tooltip", SymbolRegular.Filter20),
            new(SidebarTab.Analysis, "editor_tabs_analysis", SymbolRegular.ChartMultiple20),
            new(SidebarTab.TileEntities, "editor_tabs_tileentities", shortNameKey: "sidebar_short_entities", geometryKey: "TileEntityIconGeometry"),
            new(SidebarTab.NbtExplorer, "nbt_explorer_title", SymbolRegular.Database20, "sidebar_short_nbt")),
        .. Group("sidebar_group_characters", 0x9D, 0xDD, 0xC0,
            new(SidebarTab.Npc, "editor_tabs_npc", SymbolRegular.People20, "sidebar_short_npcs"),
            new(SidebarTab.Bestiary, "tool_bestiary_title", SymbolRegular.Trophy20),
            new(SidebarTab.Banners, "editor_tabs_banners", geometryKey: "BannerIconGeometry")),
        .. Group("sidebar_group_creative", 0xE9, 0xE2, 0x94,
            new(SidebarTab.Creative, "editor_tabs_creative", SymbolRegular.Sparkle20, "sidebar_short_powers"),
            new(SidebarTab.PlayerEditor, "player_editor_tooltip", shortNameKey: "sidebar_short_player", geometryKey: "PlayerIconGeometry")),
        .. Group("sidebar_group_scripts", 0xCD, 0xB6, 0xF7,
            new SidebarPanel(SidebarTab.Scripting, "sidebar_scripting_tooltip", SymbolRegular.Code20, "sidebar_group_scripts"))
    ];

    public static SidebarPanel[] ByIndex { get; } = DefaultOrder.OrderBy(panel => panel.Id).ToArray();
    private static readonly ObservableCollection<SidebarPanel> MutableOrder = new(DefaultOrder);
    public static ReadOnlyObservableCollection<SidebarPanel> OrderedPanels { get; } = new(MutableOrder);

    static SidebarPanel()
    {
        UpdateOrder();
        UserSettingsService.Current.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(UserSettings.SidebarPanelOrder))
                UpdateOrder();
        };
    }

    public void Move(int offset)
    {
        var order = OrderedPanels.Select(panel => panel.Id).ToArray();
        int from = Position;
        int to = from + offset;
        if (to < 0 || to >= order.Length)
            return;

        (order[from], order[to]) = (order[to], order[from]);
        UserSettingsService.Current.SidebarPanelOrder = order;
    }

    public static void ResetOrder() => UserSettingsService.Current.SidebarPanelOrder = [];

    internal void MoveRelativeTo(SidebarPanel target, bool after)
    {
        if (ReferenceEquals(this, target))
            return;

        var order = OrderedPanels.Select(panel => panel.Id).ToList();
        order.Remove(Id);
        order.Insert(order.IndexOf(target.Id) + (after ? 1 : 0), Id);
        UserSettingsService.Current.SidebarPanelOrder = order;
    }

    private static void UpdateOrder()
    {
        var order = UserSettingsService.Current.SidebarPanelOrder
            .Concat(DefaultOrder.Select(panel => panel.Id)).Distinct()
            .Select(id => ByIndex[(int)id]).ToArray();
        for (var index = 0; index < order.Length; index++)
        {
            int current = MutableOrder.IndexOf(order[index]);
            if (current != index)
                MutableOrder.Move(current, index);
        }

        foreach (var panel in OrderedPanels)
        {
            panel.PropertyChanged?.Invoke(panel, new PropertyChangedEventArgs(nameof(Position)));
            panel.PropertyChanged?.Invoke(panel, new PropertyChangedEventArgs(nameof(CanMoveUp)));
            panel.PropertyChanged?.Invoke(panel, new PropertyChangedEventArgs(nameof(CanMoveDown)));
            panel.PropertyChanged?.Invoke(panel, new PropertyChangedEventArgs(nameof(GroupHeading)));
        }
    }

    private static SidebarPanel[] Group(string name, byte red, byte green, byte blue, params SidebarPanel[] panels)
    {
        var brush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(red, green, blue));
        brush.Freeze();
        foreach (var panel in panels)
        {
            panel._groupNameKey = name;
            panel.Color = brush;
        }
        return panels;
    }
}
