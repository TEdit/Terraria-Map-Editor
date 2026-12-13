using System;
using System.Collections.Generic;
using System.Linq;
using TEdit.Configuration;
using TEdit.Editor;
using TEdit.Geometry;
using TEdit.Terraria;
using TEdit.Terraria.Objects;
using TEdit.Terraria.TModLoader;
using TEdit5.Services;

namespace TEdit5.ViewModels.Inspect;

/// <summary>The browser uses world UVs. No texture or game-view type is needed to select a style.</summary>
public sealed partial class SpriteBrowserViewModel : ReactiveObject
{
    private readonly SpriteSheet[] _sheets;
    private readonly Dictionary<SpriteSheet, TileProperty> _tileBySheet = [];
    private readonly Dictionary<ushort, TileProperty> _originals = [];
    private readonly Dictionary<ushort, TileProperty> _tiles = [];
    private readonly Dictionary<ushort, ModTileOverride> _overrides = [];
    private readonly SpriteOverrides _store;
    internal World? World { get; }
    internal event Action? SheetsChanged;
    private readonly Dictionary<ushort, string[]> _biomes = [];
    private string _filter = "";
    private bool _vanilla, _mods;
    private SpriteSheet? _selectedSheet;
    private SpriteItem? _selectedStyle;
    private int _automaticIndex;
    private int _cursorX, _cursorY;
    private int? _manualIndex;
    [Reactive] private double _thumbnailSize = 48;

    public SpriteBrowserViewModel(World world, string? dataDirectory = null) : this(WorldConfiguration.TileProperties.Where(t =>
        t.Id < WorldConfiguration.TileCount || world.TwldData?.VirtualTileIdToMapIndex.ContainsKey((ushort)t.Id) == true), dataDirectory)
    {
        World = world;
        Vanilla = true;
    }

    internal SpriteBrowserViewModel(IEnumerable<TileProperty> tiles, string? dataDirectory = null)
    {
        _store = new SpriteOverrides(dataDirectory);
        var sheets = new List<SpriteSheet>();
        foreach (var original in tiles.Where(t => t.IsFramed && t.Id >= 0 && t.Id <= ushort.MaxValue))
        {
            var saved = _store.Read(original);
            var tile = SpriteOverrides.Apply(original, saved);
            bool mod = tile.Id >= WorldConfiguration.TileCount;
            if (!mod && tile.Frames is not { Count: > 0 }) continue;
            var sheet = CreateSheet(tile);
            sheets.Add(sheet);
            _tileBySheet.Add(sheet, tile);
            _originals[sheet.Tile] = original;
            _tiles[sheet.Tile] = tile;
            if (saved != null) _overrides[sheet.Tile] = saved;
            HasModSprites |= mod;
            if (tile.BiomeVariants is { Count: > 0 })
                _biomes[sheet.Tile] = tile.BiomeVariants.Select(b => WorldConfiguration.GetLocalizedSpriteStyle(b.Name)).ToArray();
        }
        _sheets = sheets.ToArray();
        Sheets = _sheets;
        if (ContentVersionFilter.IsActive) Refresh();
    }

    internal bool HasModSprites { get; }
    internal TileProperty? ModTile(ushort id) => id >= WorldConfiguration.TileCount ? Tile(id) : null;
    internal TileProperty? Tile(ushort id) => _tiles.GetValueOrDefault(id);
    internal short[]? RowHeights(ushort id) => _overrides.GetValueOrDefault(id)?.CoordinateHeights;

    internal SpriteSheetEditorViewModel Edit(TileProperty tile, int index)
    {
        var id = (ushort)tile.Id;
        return new SpriteSheetEditorViewModel(tile, index, _overrides.GetValueOrDefault(id),
            (value, selected) => Apply(id, value, selected));
    }

    private TileProperty Apply(ushort id, ModTileOverride? value, int selected)
    {
        var original = _originals[id];
        var saved = value ?? _store.Read(original, bundledOnly: true);
        var tile = SpriteOverrides.Apply(original, saved);
        var next = CreateSheet(tile);
        var index = Array.FindIndex(_sheets, sheet => sheet.Tile == id);
        _store.Write(original, value);
        if (saved != null) _overrides[id] = saved;
        else _overrides.Remove(id);
        _tiles[id] = tile;
        _tileBySheet.Remove(_sheets[index]);
        _tileBySheet[next] = tile;
        _sheets[index] = next;
        var biome = SelectedSheet?.Tile == id ? _manualIndex : null;
        SelectedSheet = null;
        Refresh();
        if (Sheets.Contains(next))
        {
            SetSheet(next);
            if (biome.HasValue)
            {
                AutoBiome = false;
                SelectedBiomeIndex = biome.Value;
            }
            SelectedStyle = Styles.FirstOrDefault(style => style.Style == selected) ?? Styles.FirstOrDefault();
        }
        SheetsChanged?.Invoke();
        return tile;
    }

    public event Action? StyleSelected;
    public IReadOnlyList<SpriteSheet> AllSheets => _sheets;
    public SpriteSheet[] Sheets { get; private set; }
    public SpriteItem[] Styles { get; private set; } = [];
    public TileProperty? SelectedTile => _selectedSheet != null ? _tileBySheet.GetValueOrDefault(_selectedSheet) : null;
    public bool CanEdit => SelectedTile != null;

    private static SpriteSheet CreateSheet(TileProperty tile)
    {
        var size = tile.FrameSize is { Length: > 0 } ? tile.FrameSize : [new Vector2Short(1, 1)];
        var sheet = new SpriteSheet
        {
            Tile = (ushort)tile.Id, Name = tile.Name, LocalizedName = tile.LocalizedName,
            SizeTiles = size, SizePixelsRender = tile.TextureGrid, SizePixelsInterval = tile.TextureGrid + tile.FrameGap,
            IsAnimated = tile.IsAnimated
        };
        var frames = tile.Frames is { Count: > 0 } ? tile.Frames : [new FrameProperty { Name = tile.Name }];
        foreach (var frame in frames)
        {
            var style = new SpriteItem
            {
                Tile = sheet.Tile, Style = sheet.Styles.Count, Name = frame.ToString(),
                LocalizedName = WorldConfiguration.GetLocalizedFrameName(tile, frame), UV = frame.UV,
                SizeTiles = frame.Size.X > 0 && frame.Size.Y > 0 ? frame.Size : size[0],
                SizePixelsInterval = sheet.SizePixelsInterval, Anchor = frame.Anchor,
                StyleColor = frame.Color.A > 0 ? frame.Color : tile.Color
            };
            SpritePreviewConfiguration.Configure(style, tile, frame);
            sheet.Styles.Add(style);
        }
        return sheet;
    }

    public string Filter
    {
        get => _filter;
        set
        {
            this.RaiseAndSetIfChanged(ref _filter, value ?? "");
            Refresh();
        }
    }

    public bool Vanilla
    {
        get => _vanilla;
        set
        {
            this.RaiseAndSetIfChanged(ref _vanilla, value);
            if (value) this.RaiseAndSetIfChanged(ref _mods, false, nameof(Mods));
            Refresh();
        }
    }

    public bool Mods
    {
        get => _mods;
        set
        {
            this.RaiseAndSetIfChanged(ref _mods, value);
            if (value) this.RaiseAndSetIfChanged(ref _vanilla, false, nameof(Vanilla));
            Refresh();
        }
    }

    public SpriteSheet? SelectedSheet
    {
        get => _selectedSheet;
        set
        {
            if (_selectedSheet == value) return;
            SetSheet(value);
            SelectedStyle = value == null ? null : Styles.FirstOrDefault();
        }
    }

    public SpriteItem? SelectedStyle
    {
        get => _selectedStyle;
        set
        {
            if (_selectedStyle == value) return;
            if (value != null && SelectedSheet?.Tile != value.Tile)
                SetSheet(Sheets.FirstOrDefault(s => s.Tile == value.Tile));
            this.RaiseAndSetIfChanged(ref _selectedStyle, value);
            if (value != null) StyleSelected?.Invoke();
        }
    }

    internal void Pick(SpriteItem style)
    {
        // Sampling an existing tile is independent of a previous browser search.
        // Bring its sheet into view without changing the content-version lock.
        if (style.Tile >= WorldConfiguration.TileCount && Vanilla) Mods = true;
        else if (style.Tile < WorldConfiguration.TileCount && Mods) Vanilla = true;
        if (Filter.Length != 0 && !Styles.Contains(style)) Filter = "";
        SelectedStyle = style;
    }

    private void SetSheet(SpriteSheet? sheet)
    {
        this.RaiseAndSetIfChanged(ref _selectedSheet, sheet, nameof(SelectedSheet));
        this.RaisePropertyChanged(nameof(SelectedTile));
        this.RaisePropertyChanged(nameof(CanEdit));
        RefreshStyles();
        _manualIndex = null;
        UpdateBiome(_cursorX, _cursorY);
        this.RaisePropertyChanged(nameof(Biomes));
        this.RaisePropertyChanged(nameof(HasBiomes));
        this.RaisePropertyChanged(nameof(AutoBiome));
        this.RaisePropertyChanged(nameof(SelectedBiomeIndex));
    }

    public string[] Biomes => SelectedSheet != null && _biomes.TryGetValue(SelectedSheet.Tile, out var names) ? names : [];
    public bool HasBiomes => Biomes.Length > 0;
    public bool AutoBiome
    {
        get => _manualIndex == null;
        set
        {
            _manualIndex = value || !HasBiomes ? null : SelectedBiomeIndex;
            this.RaisePropertyChanged();
            this.RaisePropertyChanged(nameof(SelectedBiomeIndex));
        }
    }

    public int SelectedBiomeIndex
    {
        get => HasBiomes ? Math.Clamp(_manualIndex ?? _automaticIndex, 0, Biomes.Length - 1) : -1;
        set
        {
            if (value < 0 || value >= Biomes.Length || AutoBiome) return;
            _manualIndex = value;
            this.RaisePropertyChanged();
        }
    }

    internal void UpdateBiome(int x, int y)
    {
        _cursorX = x;
        _cursorY = y;
        if (World?.Tiles == null || !HasBiomes) return;
        SetAutoBiome(SelectedSheet?.Tile switch
        {
            5 => World.GetTreeTypeAtPosition(x, y) + 1,
            323 => World.GetPalmTreeTypeAtPosition(x, y),
            _ => 0
        });
    }

    public void SetAutoBiome(int index)
    {
        if (index == _automaticIndex) return;
        _automaticIndex = index;
        if (AutoBiome) this.RaisePropertyChanged(nameof(SelectedBiomeIndex));
    }

    public void Clear()
    {
        SelectedSheet = null;
        Filter = "";
    }

    private string[] Terms => Filter.Split(['/', ',', ' '], StringSplitOptions.RemoveEmptyEntries);
    private static bool Matches(string[] terms, string raw, string localized) =>
        terms.Any(t => raw.Contains(t, StringComparison.OrdinalIgnoreCase) || localized.Contains(t, StringComparison.OrdinalIgnoreCase));

    internal void RefreshContentVersion() => Refresh();

    private static bool Allowed(SpriteItem style) => ContentVersionFilter.IsSpriteStyleAllowed(style.Tile, style.UV);

    private void Refresh()
    {
        var terms = Terms;
        Sheets = _sheets.Where(sheet =>
        {
            if (!ContentVersionFilter.IsTileAllowed(sheet.Tile)) return false;
            var mod = sheet.Tile >= WorldConfiguration.TileCount;
            if (mod ? Vanilla : Mods) return false;
            return terms.Length == 0 || terms.Any(term => sheet.Tile.ToString().StartsWith(term, StringComparison.Ordinal))
                || Matches(terms, sheet.Name, sheet.LocalizedName)
                || sheet.Styles.Any(style => Allowed(style) && Matches(terms, style.Name, style.LocalizedName));
        }).ToArray();
        this.RaisePropertyChanged(nameof(Sheets));
        if (SelectedSheet != null && !Sheets.Contains(SelectedSheet)) SelectedSheet = null;
        RefreshStyles();
    }

    private void RefreshStyles()
    {
        var terms = Terms;
        IEnumerable<SpriteSheet> visible = SelectedSheet != null ? [SelectedSheet] : terms.Length > 0 ? Sheets : [];
        Styles = visible.SelectMany(sheet =>
                terms.Length == 0 || terms.Contains(sheet.Tile.ToString()) || Matches(terms, sheet.Name, sheet.LocalizedName)
                    ? sheet.Styles : sheet.Styles.Where(style => Matches(terms, style.Name, style.LocalizedName)))
            .Where(Allowed).OrderBy(style => style.LocalizedName).ToArray();
        this.RaisePropertyChanged(nameof(Styles));
        if (SelectedStyle != null && !Styles.Contains(SelectedStyle)) SelectedStyle = null;
    }
}
