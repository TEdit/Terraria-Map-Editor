using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.VisualTree;
using TEdit.Properties;
using TEdit.Terraria;

namespace TEdit5.Views.Tools;

/// <summary>Palette list with the WPF picker’s persistent search and vanilla/mod split.</summary>
public sealed class TabbedMaterialPicker : Border
{
    public static readonly StyledProperty<int> SelectedIdProperty =
        AvaloniaProperty.Register<TabbedMaterialPicker, int>(nameof(SelectedId), defaultBindingMode: BindingMode.TwoWay);

    private readonly TextBox _search = MaterialPicker.CreateSearchBox();
    private readonly ListBox _list = new() { Height = 130, BorderThickness = new Thickness(0) };
    internal double ListHeight { get => _list.Height; set => _list.Height = value; }
    internal double ListTop(ScrollViewer pane) => (_list.TranslatePoint(default, pane)?.Y ?? 0) + pane.Offset.Y;
    private readonly ToggleButton _vanilla = new() { Content = Language.sprite_vanilla_label };
    private readonly ToggleButton _mods = new() { Content = Language.picker_tab_mods };
    private bool _synchronizing;
    private MaterialKind _kind;

    public MaterialKind Kind
    {
        get => _kind;
        set
        {
            _kind = value;
            _search.PlaceholderText = IsWall ? Language.picker_search_walls_placeholder : Language.picker_search_tiles_placeholder;
            SelectTab(SelectedId >= ModThreshold);
        }
    }

    private bool IsWall => Kind is MaterialKind.Wall or MaterialKind.WallMask;
    private int ModThreshold => IsWall ? WorldConfiguration.WallCount : WorldConfiguration.TileCount;

    public int SelectedId
    {
        get => GetValue(SelectedIdProperty);
        set => SetValue(SelectedIdProperty, value);
    }

    public TabbedMaterialPicker()
    {
        var tabs = new UniformGrid { Columns = 2, Children = { _vanilla, _mods } };
        foreach (var tab in new[] { _vanilla, _mods })
        {
            tab.Margin = new Thickness(1, 0);
            tab.HorizontalAlignment = HorizontalAlignment.Stretch;
            tab.HorizontalContentAlignment = HorizontalAlignment.Center;
            tab.FontSize = 11;
            tab.Click += (_, _) => SelectTab(tab == _mods);
        }
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        ScrollViewer.SetAllowAutoHide(_list, false);
        // The picker owns the wheel, even when clipped or already at either end.
        ScrollViewer.SetIsScrollChainingEnabled(_list, false);
        CompactListScroll.Attach(_list, 25);
        _list.ItemTemplate = new FuncDataTemplate<MaterialChoice>((choice, _) =>
        {
            if (choice == null || choice.Id < ModThreshold) return MaterialPicker.Row(choice, Kind);
            var row = MaterialPicker.Row(choice, Kind, showId: false)!;
            if (!choice.StartsModGroup) return row;
            return new StackPanel { Children =
            {
                new TextBlock { Text = choice.ModName, FontWeight = Avalonia.Media.FontWeight.SemiBold,
                    TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis },
                row
            } };
        });
        _list.SelectionChanged += (_, _) =>
        {
            if (!_synchronizing && _list.SelectedItem is MaterialChoice choice)
                SetCurrentValue(SelectedIdProperty, choice.Id);
        };
        _search.TextChanged += (_, _) => Filter();
        Child = new StackPanel { Spacing = 3, Children = { _search, tabs, _list } };
        Padding = new Thickness(4);
        CornerRadius = new CornerRadius(4);
        MaterialPicker.ObserveWorld(this, () => SelectTab(SelectedId >= ModThreshold));
        this.ObserveContentVersion(Filter);
    }

    private void SelectTab(bool mods)
    {
        _mods.IsChecked = mods;
        _vanilla.IsChecked = !mods;
        Filter();
    }

    private void Filter()
    {
        var query = _search.Text?.Trim() ?? string.Empty;
        _synchronizing = true;
        try
        {
            var found = MaterialChoice.VisibleCatalog(Kind, this)
                .Where(item => (item.Id >= ModThreshold) == _mods.IsChecked && item.Matches(query));
            var choices = (_mods.IsChecked == true ? GroupMods(found) : found).ToArray();
            _list.ItemsSource = choices;
            _list.SelectedItem = choices.FirstOrDefault(item => item.Id == SelectedId);
            if (_list.SelectedIndex >= 0) _list.ScrollIntoView(_list.SelectedIndex);
        }
        finally { _synchronizing = false; }
    }

    internal static IEnumerable<MaterialChoice> GroupMods(IEnumerable<MaterialChoice> choices)
    {
        string? previous = null;
        foreach (var item in choices.OrderBy(c => c.ModName).ThenBy(c => c.ShortName))
        {
            yield return item with { StartsModGroup = item.ModName.Length != 0 && previous != item.ModName };
            previous = item.ModName;
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SelectedIdProperty && (_list.SelectedItem as MaterialChoice)?.Id != SelectedId)
            SelectTab(SelectedId >= ModThreshold);
    }
}
