using System;
using System.Collections.Generic;
using System.Linq;
using TEdit.Common;
using TEdit.Configuration;
using TEdit.Geometry;
using TEdit.Terraria;

namespace TEdit.Editor.Search;

public enum QueryCategory { Items, Tiles, Walls, Liquids, Wires, Sprites }

public record QueryChoice(QueryCategory Category, int Id, string Name, Vector2Short? UV = null,
    string? Identity = null, TEditColor? Color = null)
{
    public bool IsAllowed => Category switch
    {
        QueryCategory.Items => ContentVersionFilter.IsItemAllowed(Id),
        QueryCategory.Walls => ContentVersionFilter.IsWallAllowed(Id),
        QueryCategory.Sprites when UV is { } uv => ContentVersionFilter.IsSpriteStyleAllowed(Id, uv),
        QueryCategory.Tiles or QueryCategory.Sprites => ContentVersionFilter.IsTileAllowed(Id),
        _ => true
    };
    public string PreviewKind => Category switch
    {
        QueryCategory.Items => "Item",
        QueryCategory.Walls => "Wall",
        _ => "Tile"
    };
    public bool HasPreview => Id >= 0 && Category is not (QueryCategory.Liquids or QueryCategory.Wires);
    public int PreviewId => HasPreview ? Id : -1;
    public int U => UV?.X ?? -1;
    public int V => UV?.Y ?? -1;

    public override string ToString() => UV is { } uv
        ? $"{Id}  {Name} ({uv.X}, {uv.Y})"
        : $"{Id}  {Name}";
}

public record WorldMatch(string Name, string Kind, int X, int Y, double? Distance, object? Source = null)
{
    public QueryChoice? Choice { get; init; }

    public override string ToString()
    {
        var label = $"{Name} @ {X}, {Y} ({Kind})";
        return Distance is { } distance
            ? label + " " + string.Format(EditorText.Get("find_distance_label"), Math.Round(distance))
            : label;
    }
}

public record SearchResults(IReadOnlyList<WorldMatch> Rows, int Total)
{
    // A dense world can have millions of hits. Keep one bit per tile, independent
    // of the row limit. Script-created result lists do not request a map overlay.
    private readonly System.Collections.BitArray? _hits;
    private readonly int _width, _height;

    internal SearchResults(IReadOnlyList<WorldMatch> rows, int total, int width, int height,
        System.Collections.BitArray? hits) : this(rows, total)
    {
        _width = width;
        _height = height;
        _hits = hits;
    }

    public bool HasOverlay => _hits != null;
    public bool IsHighlighted(int x, int y) =>
        _hits != null && (uint)x < (uint)_width && (uint)y < (uint)_height && _hits[y * _width + x];

    public string Summary(int index) => Total == 0 ? EditorText.Get("find_no_results") :
        Total > Rows.Count ? string.Format(EditorText.Get("find_result_summary_limited"), index + 1, Rows.Count, Total)
            : string.Format(EditorText.Get("find_result_summary"), index + 1, Rows.Count);
}

/// <summary>Immutable snapshot of a multi-tab selection shared by Find and Filter.</summary>
public sealed class WorldQuery
{
    private const int DisplayLimit = 1000;
    private readonly Dictionary<int, string> _items = [], _tiles = [], _walls = [], _sprites = [];
    private readonly Dictionary<(int Id, short U, short V), string> _frames = [];
    private readonly HashSet<int> _liquids = [], _wires = [];
    private readonly HashSet<int> _spriteIds = [];
    private readonly QueryChoice[] _selected;
    private readonly HashSet<(int Id, short U, short V)> _hiddenStyles = [];

    public WorldQuery(IEnumerable<QueryChoice> selected)
    {
        _selected = selected.Where(choice => choice.IsAllowed).ToArray();
        foreach (var choice in _selected)
        {
            switch (choice.Category)
            {
                case QueryCategory.Items: _items[choice.Id] = choice.Name; break;
                case QueryCategory.Tiles: _tiles[choice.Id] = choice.Name; break;
                case QueryCategory.Walls: _walls[choice.Id] = choice.Name; break;
                case QueryCategory.Wires: _wires.Add(choice.Id); break;
                case QueryCategory.Liquids: _liquids.Add(choice.Id); break;
                case QueryCategory.Sprites:
                    _spriteIds.Add(choice.Id);
                    if (choice.UV is { } uv) _frames[(choice.Id, uv.X, uv.Y)] = choice.Name;
                    else _sprites[choice.Id] = choice.Name;
                    break;
            }
        }

        // Find and Filter run on worker threads. Snapshot unavailable variants on the UI thread
        // so a whole-sheet selection cannot match a hidden child or read mutable global state.
        if (ContentVersionFilter.IsActive)
        {
            foreach (var id in _sprites.Keys)
            {
                if (WorldConfiguration.GetTileProperties(id)?.Frames is not { } frames) continue;
                foreach (var frame in frames)
                    if (!ContentVersionFilter.IsSpriteStyleAllowed(id, frame.UV))
                        _hiddenStyles.Add((id, frame.UV.X, frame.UV.Y));
            }
        }
    }

    public WorldQuery ForContentVersion()
    {
        if (_sprites.Count == 0 && _selected.All(choice => choice.IsAllowed)) return this;
        var next = new WorldQuery(_selected);
        return next._selected.Length == _selected.Length && next._hiddenStyles.SetEquals(_hiddenStyles) ? this : next;
    }

    public bool HasSprites => _spriteIds.Count > 0;
    private bool HasMapCriteria => _tiles.Count + _walls.Count + _spriteIds.Count > 0;

    public bool HasClipboardCriteria => HasMapCriteria || _liquids.Count != 0 || _wires.Count != 0;
    public bool ExcludeTile(int type) => !_tiles.ContainsKey(type) && !_spriteIds.Contains(type);
    public bool ExcludeTile(World world, int x, int y)
    {
        ref readonly var tile = ref world.Tiles[x, y];
        return !_tiles.ContainsKey(tile.IsActive ? tile.Type : -1) &&
            (!tile.IsActive || !_spriteIds.Contains(tile.Type) || SpriteName(world, tile.Type, world.GetAnchor(x, y)) == null);
    }
    public bool ExcludeWall(int type) => !_walls.ContainsKey(type);
    public bool ExcludeLiquid(int type) => !_liquids.Contains(type);
    // ClipboardBuffer uses red/blue/green/yellow bit flags. The picker uses sequential IDs.
    public bool ExcludeWire(int flag) => !_wires.Contains(flag switch { 4 => 3, 8 => 4, _ => flag });

    public bool Matches(World world, int x, int y)
    {
        ref readonly var t = ref world.Tiles[x, y];
        if (_tiles.ContainsKey(t.IsActive ? t.Type : -1) || _walls.ContainsKey(t.Wall)
            || (t.HasLiquid && _liquids.Contains((int)t.LiquidType))
            || (t.WireRed && _wires.Contains(1)) || (t.WireBlue && _wires.Contains(2))
            || (t.WireGreen && _wires.Contains(3)) || (t.WireYellow && _wires.Contains(4))) return true;
        return t.IsActive && _spriteIds.Contains(t.Type) && SpriteName(world, t.Type, world.GetAnchor(x, y)) != null;
    }

    private string? SpriteName(World world, int id, Vector2Int32 anchor)
    {
        if (!world.ValidTileLocation(anchor.X, anchor.Y)) return null;
        ref readonly var tile = ref world.Tiles[anchor.X, anchor.Y];
        if (_hiddenStyles.Contains((id, tile.U, tile.V))) return null;
        if (_sprites.TryGetValue(id, out var sprite)) return sprite;
        return _frames.GetValueOrDefault((id, tile.U, tile.V));
    }

    public int CountMatches(World world)
    {
        int count = 0;
        for (int x = 0; x < world.TilesWide; x++)
        for (int y = 0; y < world.TilesHigh; y++)
            if (Matches(world, x, y)) count++;
        return count;
    }

    public SearchResults Find(World world, bool distance, RectangleInt32? selection = null, SelectionRegion? shape = null)
    {
        var rows = new List<WorldMatch>();
        int total = 0;
        System.Collections.BitArray? hits = null;
        void Highlight(int x, int y, bool footprint)
        {
            if (!world.ValidTileLocation(x, y)) return;
            int width = world.TilesWide, height = world.TilesHigh;
            hits ??= new System.Collections.BitArray(checked(width * height));
            hits[y * width + x] = true;
            if (!footprint) return;
            ref readonly var tile = ref world.Tiles[x, y];
            if (!tile.IsActive || tile.Type >= WorldConfiguration.TileProperties.Count) return;
            var size = WorldConfiguration.TileProperties[tile.Type].GetFrameSize(tile.V);
            for (int py = y; py < y + size.Y && py < height; py++)
            for (int px = x; px < x + size.X && px < width; px++)
                if (shape?.Contains(px, py) != false) hits[py * width + px] = true;
        }

        void Add(string name, string kind, int x, int y, int id, object? source = null,
            QueryCategory category = QueryCategory.Items, Vector2Short? uv = null)
        {
            Highlight(x, y, source != null || category == QueryCategory.Sprites);
            if (++total > DisplayLimit) return;
            double dx = x - world.SpawnX, dy = y - world.SpawnY;
            rows.Add(new(name, kind, x, y, distance ? Math.Sqrt(dx * dx + dy * dy) : null, source)
                { Choice = new(category, id, name, uv) });
        }

        if (_items.Count > 0)
        {
            foreach (var chest in world.Chests)
            {
                if (selection is { } area && !area.Contains(chest.X, chest.Y) || shape?.Contains(chest.X, chest.Y) == false) continue;
                foreach (var item in chest.Items)
                    if (item != null && _items.TryGetValue(item.NetId, out var name))
                        Add(name, EditorText.Get("find_result_type_chest"), chest.X, chest.Y, item.NetId, chest);
            }
            foreach (var entity in world.TileEntities)
            {
                if (selection is { } area && !area.Contains(entity.PosX, entity.PosY) || shape?.Contains(entity.PosX, entity.PosY) == false) continue;
                if (_items.TryGetValue(entity.NetId, out var single))
                    Add(single, EditorText.Get("find_result_type_tile_entity"), entity.PosX, entity.PosY, entity.NetId, entity);
                foreach (var item in entity.Items.Concat(entity.Dyes).Concat(entity.Misc))
                    if (item != null && _items.TryGetValue(item.Id, out var name))
                        Add(name, EditorText.Get("find_result_type_tile_entity"), entity.PosX, entity.PosY, item.Id, entity);
            }
        }

        if (HasMapCriteria)
        {
            int left = Math.Max(0, selection?.Left ?? 0), top = Math.Max(0, selection?.Top ?? 0);
            int right = Math.Min(world.TilesWide, selection?.Right ?? world.TilesWide);
            int bottom = Math.Min(world.TilesHigh, selection?.Bottom ?? world.TilesHigh);
            var seen = new HashSet<(int X, int Y)>();
            for (int x = left; x < right; x++)
            for (int y = top; y < bottom; y++)
            {
                if (shape?.Contains(x, y) == false) continue;
                ref readonly var t = ref world.Tiles[x, y];
                if (_tiles.TryGetValue(t.IsActive ? t.Type : -1, out var tile))
                    Add(tile, EditorText.Get("find_result_type_tile"), x, y, t.IsActive ? t.Type : -1, category: QueryCategory.Tiles);
                if (_walls.TryGetValue(t.Wall, out var wall))
                    Add(wall, EditorText.Get("find_result_type_wall"), x, y, t.Wall, category: QueryCategory.Walls);
                if (!t.IsActive || !_spriteIds.Contains(t.Type)) continue;
                var anchor = world.GetAnchor(x, y);
                if (shape?.Contains(anchor.X, anchor.Y) == false || SpriteName(world, t.Type, anchor) is not { } name) continue;
                // Some animated or edited sheets have cells outside the catalog's
                // nominal footprint. Record the hit before collapsing rows by anchor.
                Highlight(x, y, false);
                // Most anchors are visited directly. Only track those outside the selected
                // rectangle, where several visible fragments may refer to the same sprite.
                if (anchor.X != x || anchor.Y != y)
                {
                    if (selection == null || selection.Value.Contains(anchor.X, anchor.Y) ||
                        !seen.Add((anchor.X, anchor.Y))) continue;
                }
                ref readonly var first = ref world.Tiles[anchor.X, anchor.Y];
                Add(name, EditorText.Get("find_result_type_sprite"), anchor.X, anchor.Y, t.Type,
                    category: QueryCategory.Sprites, uv: new Vector2Short(first.U, first.V));
            }
        }

        if (distance) rows.Sort((a, b) => Nullable.Compare(a.Distance, b.Distance));
        return new(rows, total, world.TilesWide, world.TilesHigh, hits);
    }
}
