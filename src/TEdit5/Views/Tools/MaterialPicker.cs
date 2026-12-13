using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using TEdit.Common;
using TEdit.Configuration;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit.Terraria.DataModel;
using TEdit.Terraria.Loaders;
using TEdit.Terraria.Objects;
using TEdit.Terraria.TModLoader;
using TEdit5.ViewModels;

namespace TEdit5.Views.Tools;

public enum MaterialKind { Tile, TileMask, Wall, WallMask, Paint, Platform, Moss, Exclusion }

public sealed record MaterialChoice(int Id, string Name, TEditColor Color)
{
    public bool Matches(string query) => Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)
        || Id.ToString().StartsWith(query, StringComparison.Ordinal);

    // The standalone editor initializes the shared catalog in its chosen UI language.
    // An embedded editor may inherit a catalog initialized by a different host culture.
    // Never change the shared store or the identity names used by tools and scripts.
    private static readonly ConcurrentDictionary<string, LocalizationData> OtherLocales = new();

    internal static IEnumerable<MaterialChoice> VisibleCatalog(MaterialKind kind, Control? owner = null)
    {
        var choices = owner == null ? Catalog(kind) : ActiveCatalog(kind, owner);
        return kind switch
        {
            MaterialKind.Tile or MaterialKind.TileMask or MaterialKind.Exclusion =>
                choices.Where(c => ContentVersionFilter.IsTileAllowed(c.Id)),
            MaterialKind.Wall or MaterialKind.WallMask => choices.Where(c => ContentVersionFilter.IsWallAllowed(c.Id)),
            // The platform picker's ID is a flat style row, not a tile ID.
            MaterialKind.Platform => choices.Where(c => ContentVersionFilter.IsSpriteStyleAllowed(
                (int)TileType.Platform, new(0, (short)(c.Id * 18)))),
            _ => choices
        };
    }

    // The shared lists append mod entries on every load. The active world owns
    // the virtual IDs, so enumerate its maps once instead of reusing old entries.
    internal static IEnumerable<MaterialChoice> ActiveCatalog(MaterialKind kind, Control owner)
    {
        var choices = Catalog(kind);
        if (TopLevel.GetTopLevel(owner)?.DataContext is not MainWindowViewModel shell) return choices;
        var data = shell.SelectedDocument?.World.TwldData;
        return kind switch
        {
            MaterialKind.Wall or MaterialKind.WallMask =>
                choices.Where(c => c.Id < WorldConfiguration.WallCount).Concat(ModWalls(data)),
            MaterialKind.Tile or MaterialKind.TileMask or MaterialKind.Exclusion =>
                choices.Where(c => c.Id < WorldConfiguration.TileCount).Concat(ModTiles(data, kind == MaterialKind.Exclusion)),
            _ => choices
        };
    }

    private static IEnumerable<MaterialChoice> ModTiles(TwldData? data, bool includeFramed)
    {
        if (data == null) yield break;
        foreach (var (id, index) in data.VirtualTileIdToMapIndex)
        {
            if (id < WorldConfiguration.TileCount || (uint)index >= data.TileMap.Count) continue;
            var tile = data.TileMap[index];
            if (!includeFramed && tile.FrameImportant) continue;
            var name = tile.FullName;
            var current = id < WorldConfiguration.TileProperties.Count ? WorldConfiguration.TileProperties[id] : null;
            yield return current?.Name == name ? new(id, current.LocalizedName, current.Color)
                : new(id, name, TwldFile.GenerateModColor(name));
        }
    }

    private static IEnumerable<MaterialChoice> ModWalls(TwldData? data)
    {
        if (data == null) yield break;
        foreach (var (id, index) in data.VirtualWallIdToMapIndex)
        {
            if (id < WorldConfiguration.WallCount || (uint)index >= data.WallMap.Count) continue;
            var name = data.WallMap[index].FullName;
            var current = id < WorldConfiguration.WallProperties.Count ? WorldConfiguration.WallProperties[id] : null;
            yield return current?.Name == name ? new(id, current.LocalizedName, current.Color)
                : new(id, name, TwldFile.GenerateModColor(name));
        }
    }

    public static IEnumerable<MaterialChoice> Catalog(MaterialKind kind)
    {
        WorldConfiguration.Initialize();
        var culture = Language.Culture ?? CultureInfo.CurrentUICulture;
        var locale = LocalizationLoader.GetLocale(culture);
        var labels = locale == TerrariaDataStore.Instance.CurrentLocale ? null :
            OtherLocales.GetOrAdd(locale, static name => LocalizationLoader.LoadLocalization(name));

        MaterialChoice Tile(TileProperty tile)
        {
            var name = tile.Id < 0 ? Language.common_air
                : labels == null || tile.Key == null ? tile.LocalizedName
                : labels.Tiles.GetValueOrDefault(tile.Key) ?? labels.Items.GetValueOrDefault(tile.Key) ?? tile.Name;
            return new(tile.Id, name, tile.Color);
        }

        MaterialChoice Wall(WallProperty wall)
        {
            var name = wall.Id == 0 ? Language.wall_sky
                : labels == null || wall.Key == null ? wall.LocalizedName
                : labels.Walls.GetValueOrDefault(wall.Key) ?? labels.Items.GetValueOrDefault(wall.Key)
                    ?? labels.Items.GetValueOrDefault(wall.Key + "Wall") ?? wall.Name;
            return new(wall.Id, name, wall.Color);
        }

        MaterialChoice Paint(PaintProperty paint)
        {
            var name = paint.Id == 0 ? Language.common_none
                : labels == null || paint.Key == null ? paint.LocalizedName
                : labels.Items.GetValueOrDefault(paint.Key) ?? paint.Name;
            return new(paint.Id, name, paint.Color);
        }

        return kind switch
        {
            MaterialKind.Tile => WorldConfiguration.TileBricks.Select(Tile),
            MaterialKind.TileMask => WorldConfiguration.TileBricksMask.Select(Tile),
            MaterialKind.Wall => WorldConfiguration.WallProperties.Select(Wall),
            MaterialKind.WallMask => WorldConfiguration.WallPropertiesMask.Select(Wall),
            MaterialKind.Paint => WorldConfiguration.PaintProperties.Select(Paint),
            MaterialKind.Platform => WorldConfiguration.PlatformProperties.Select(x => new MaterialChoice(x.Id, x.LocalizedName, x.Color)),
            MaterialKind.Exclusion => WorldConfiguration.TileProperties.Select(Tile),
            MaterialKind.Moss => WorldConfiguration.MossTypesWithNone.Select(x => new MaterialChoice(x.Value,
                Language.ResourceManager.GetString($"morph_moss_{x.Key}", culture) ?? x.Key, TEditColor.Transparent)),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }
}

/// <summary>Filter by localized name or numeric ID. Typing and canceling preserve the original ID.</summary>
public sealed class MaterialPicker : Button
{
    public static readonly StyledProperty<int> SelectedIdProperty =
        AvaloniaProperty.Register<MaterialPicker, int>(nameof(SelectedId), defaultBindingMode: BindingMode.TwoWay);

    public int SelectedId
    {
        get => GetValue(SelectedIdProperty);
        set => SetValue(SelectedIdProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(Button);

    private readonly TextBox _search = CreateSearchBox();
    private readonly ListBox _results = new() { Height = 275 };
    private MaterialKind _kind;
    public MaterialKind Kind
    {
        get => _kind;
        set
        {
            _kind = value;
            _search.PlaceholderText = value switch
            {
                MaterialKind.Wall or MaterialKind.WallMask => Language.picker_search_walls_placeholder,
                MaterialKind.Tile or MaterialKind.TileMask or MaterialKind.Exclusion => Language.picker_search_tiles_placeholder,
                MaterialKind.Platform => Language.picker_search_platforms_placeholder,
                _ => Language.picker_search_placeholder
            };
            RefreshLabel();
        }
    }

    public MaterialPicker()
    {
        HorizontalAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Center;
        MinWidth = 0;
        Padding = new Thickness(6, 2);
        ScrollViewer.SetHorizontalScrollBarVisibility(_results, ScrollBarVisibility.Disabled);
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        var popup = new Flyout
        {
            Content = new DockPanel { Width = 300, MaxHeight = 320, Children = { _search, _results } }
        };
        DockPanel.SetDock(_search, Dock.Top);
        _search.Margin = new Thickness(0, 0, 0, 5);
        Flyout = popup;
        _results.ItemTemplate = new FuncDataTemplate<MaterialChoice>((item, _) => Row(item, Kind));
        _search.TextChanged += (_, _) => Filter();
        _search.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Down)
            {
                _results.SelectedIndex = 0;
                _results.Focus();
                e.Handled = true;
            }
            if (e.Key == Key.Enter && _results.Items.Count != 0)
            {
                _results.SelectedIndex = 0;
                Commit();
                e.Handled = true;
            }
        };
        _results.Tapped += (_, _) => Commit();
        _results.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            Commit();
            e.Handled = true;
        };
        popup.Opened += (_, _) =>
        {
            _search.Text = string.Empty;
            Filter();
            _search.Focus();
        };
        popup.Closed += (_, _) => _results.ItemsSource = null;
        this.ObserveContentVersion(() => { if (popup.IsOpen) Filter(); });
        ObserveWorld(this, () =>
        {
            if (Kind is MaterialKind.Tile or MaterialKind.TileMask or MaterialKind.Wall or MaterialKind.WallMask or MaterialKind.Exclusion)
            {
                RefreshLabel();
                if (popup.IsOpen) Filter();
            }
        });
    }

    internal static void ObserveWorld(Control picker, Action changed)
    {
        MainWindowViewModel? shell = null;
        picker.AttachedToVisualTree += (_, _) =>
        {
            shell = TopLevel.GetTopLevel(picker)?.DataContext as MainWindowViewModel;
            if (shell != null) shell.PropertyChanged += OnShellChanged;
            changed();
        };
        picker.DetachedFromVisualTree += (_, _) =>
        {
            if (shell != null) shell.PropertyChanged -= OnShellChanged;
            shell = null;
        };
        void OnShellChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(MainWindowViewModel.SelectedDocument)) changed();
        }
    }

    private void Filter()
    {
        var query = _search.Text?.Trim() ?? string.Empty;
        var choices = MaterialChoice.VisibleCatalog(Kind, this).Where(choice => choice.Matches(query)).ToArray();
        _results.ItemsSource = choices;
        if (query.Length == 0 && choices.FirstOrDefault(item => item.Id == SelectedId) is { } selected)
        {
            _results.SelectedItem = selected;
            _results.ScrollIntoView(selected);
        }
    }

    private void Commit()
    {
        if (_results.SelectedItem is not MaterialChoice choice) return;
        SetCurrentValue(SelectedIdProperty, choice.Id);
        Flyout?.Hide();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SelectedIdProperty)
            RefreshLabel();
    }

    private void RefreshLabel()
    {
        var choice = MaterialChoice.ActiveCatalog(Kind, this).FirstOrDefault(x => x.Id == SelectedId);
        var chevron = EditorIcons.Create("ChevronDown20", 11);
        chevron.Margin = new Thickness(5, 0, 0, 0);
        DockPanel.SetDock(chevron, Dock.Right);
        var label = Row(choice, Kind, showId: Kind != MaterialKind.Paint)
            ?? new TextBlock { Text = SelectedId.ToString() };
        Content = new DockPanel { Children = { chevron, label } };
        ToolTip.SetTip(this, _search.PlaceholderText);
    }

    internal static TextBox CreateSearchBox()
    {
        var icon = EditorIcons.Create("Search20", 13);
        icon.Margin = new Thickness(6, 0, 0, 0);
        var clear = new Button
        {
            Content = EditorIcons.Create("Dismiss20", 10), Padding = new Thickness(5, 0),
            Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            IsVisible = false, MinHeight = 18
        };
        ToolTip.SetTip(clear, Language.common_clear);
        Avalonia.Automation.AutomationProperties.SetName(clear, Language.common_clear);
        var search = new TextBox { InnerLeftContent = icon, InnerRightContent = clear, MinWidth = 0 };
        search.TextChanged += (_, _) => clear.IsVisible = !string.IsNullOrEmpty(search.Text);
        clear.Click += (_, _) =>
        {
            search.Clear();
            search.Focus();
        };
        return search;
    }

    internal static Control? Row(MaterialChoice? choice, MaterialKind kind, bool showId = true)
    {
        if (choice == null) return null;
        var color = choice.Color;
        var swatch = new Border
        {
            Width = 16, Height = 16, Margin = new Thickness(0, 0, 5, 0),
            VerticalAlignment = VerticalAlignment.Center, ClipToBounds = true,
            BorderBrush = Brushes.DimGray, BorderThickness = new Thickness(color.A == 0 ? 1 : 0),
            Background = new SolidColorBrush(Color.FromArgb(color.A, color.R, color.G, color.B)),
            Child = Preview(choice, kind)
        };
        var id = new TextBlock
        {
            Text = choice.Id.ToString(), IsVisible = showId, VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0.65, FontSize = 11, Margin = new Thickness(4, 0, 0, 0)
        };
        DockPanel.SetDock(id, Dock.Right);
        var row = new DockPanel
        {
            Children =
            {
                swatch, id,
                new TextBlock { Text = choice.Name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }
            }
        };
        ToolTip.SetTip(row, choice.Name);
        return row;
    }

    private static TilePreview? Preview(MaterialChoice choice, MaterialKind kind)
    {
        if (choice.Id < 0) return null;
        switch (kind)
        {
            case MaterialKind.Tile:
            case MaterialKind.TileMask:
            case MaterialKind.Exclusion:
                return new TilePreview { Kind = "Tile", Id = choice.Id };
            case MaterialKind.Wall:
            case MaterialKind.WallMask:
                return new TilePreview { Kind = "Wall", Id = choice.Id };
            case MaterialKind.Platform:
                var frame = WorldConfiguration.PlatformProperties.FirstOrDefault(x => x.Id == choice.Id);
                return frame == null ? null : new TilePreview
                {
                    Kind = "Tile", Id = (int)TileType.Platform, U = frame.UV.X, V = frame.UV.Y
                };
            default:
                return null;
        }
    }
}
