using System;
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

    private static readonly SidebarPanel[] DefaultOrder = SidebarDefinition.DefaultOrder.GroupBy(panel => panel.GroupKey).SelectMany(group =>
    {
        var (r, g, b) = group.First().Color;
        var brush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(r, g, b));
        brush.Freeze();
        return group.Select(definition => new SidebarPanel(definition.Id, definition.NameKey,
            definition.Symbol == null ? SymbolRegular.Empty : Enum.Parse<SymbolRegular>(definition.Symbol),
            definition.ShortNameKey, definition.GeometryKey)
        {
            _groupNameKey = definition.GroupKey,
            Color = brush
        });
    }).ToArray();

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
        var order = SidebarDefinition.Ordered(UserSettingsService.Current.SidebarPanelOrder)
            .Select(panel => ByIndex[(int)panel.Id]).ToArray();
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
}
