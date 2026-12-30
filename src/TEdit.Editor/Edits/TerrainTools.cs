using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using TEdit.Editor.Plugins;
using TEdit.Geometry;
using TEdit.Terraria;
using TEdit.Editor.Session;

namespace TEdit.Editor.Edits;

// Work on the UI thread under the document's operation lock. Yield between
// batches so long world-wide runs can still present the window.
public static class TerrainTools
{
    private sealed class Edit(EditorSession document, string label, bool selection, bool undo) : IDisposable
    {
        private bool _changed;
        public RectangleInt32 Area { get; } = Bounds(document, selection);

        private static RectangleInt32 Bounds(EditorSession doc, bool selected)
        {
            var bounds = new RectangleInt32(0, 0, doc.World.TilesWide, doc.World.TilesHigh);
            return selected && doc.Selection.IsActive
                ? RectangleInt32.Intersect(doc.Selection.SelectionArea, bounds) : bounds;
        }

        public bool Includes(int x, int y) => !selection || document.Selection.IsValid(x, y);

        public void Set(int x, int y, Tile tile)
        {
            if (!Includes(x, y) || document.World.Tiles[x, y] == tile) return;
            if (undo) document.UndoManager.SaveTile(x, y);
            document.World.Tiles[x, y] = tile;
            _changed = true;
        }

        public void Dispose()
        {
            if (!_changed) return;
            if (undo) document.UndoManager.SaveUndo(label);
            else document.MarkModified();
            document.NotifyRegion(Area.Left, Area.Top, Area.Height, Area.Width);
        }
    }

    public sealed record ShuffleOptions(int Seed, bool Selection, bool Undo, bool TilesOnly,
        bool IncludeFramed, bool ProtectSupports, int Percent, bool CountWalls, bool CountLiquids, bool ChanceForAll);

    public static async Task ShuffleAsync(EditorSession doc, ShuffleOptions options)
    {
        using var operation = doc.EnterMutation();
        using var edit = new Edit(doc, EditorText.Get("plugin_blockshuffle_title"), options.Selection, options.Undo);
        var world = doc.World;
        var area = edit.Area;
        var rng = new Random(options.Seed);
        var protectedTypes = new bool[WorldConfiguration.TileCount];
        for (int i = 0; i < protectedTypes.Length; i++)
        {
            var p = WorldConfiguration.GetTileProperties(i);
            protectedTypes[i] = TileTypes.IsChest(i) || TileTypes.IsSign(i) || TileTypes.IsTileEntity(i)
                || i is 12 or 26 or 31 or 231 or 237 or 238 or 488 or 639
                || (!options.IncludeFramed || options.TilesOnly) && p.IsFramed
                || options.TilesOnly && (!p.IsSolid || i < world.TileFrameImportant.Length && world.TileFrameImportant[i]);
        }

        var entities = new HashSet<(int, int)>();
        foreach (var chest in world.Chests) entities.Add((chest.X, chest.Y));
        foreach (var sign in world.Signs) entities.Add((sign.X, sign.Y));
        foreach (var entity in world.TileEntities) entities.Add((entity.PosX, entity.PosY));
        if (world.TwldData is { } data)
            foreach (var entity in data.ModTileEntities)
                if (entity.ContainsKey("X") && entity.ContainsKey("Y"))
                    entities.Add((entity.GetShort("X"), entity.GetShort("Y")));

        bool Blocked(int x, int y)
        {
            var t = world.Tiles[x, y];
            return t.IsActive && (t.Type >= protectedTypes.Length || protectedTypes[t.Type])
                || entities.Contains((x, y)) || world.TwldData?.ModTileGrid?.ContainsKey((x, y)) == true;
        }

        bool Support(int x, int y) =>
            (y > 0 && Blocked(x, y - 1)) || options.TilesOnly &&
            ((x > 0 && Blocked(x - 1, y)) || (x + 1 < world.TilesWide && Blocked(x + 1, y)) ||
             (y + 1 < world.TilesHigh && Blocked(x, y + 1)));

        // Sample once. Resampling destinations would duplicate or lose blocks.
        var positions = new List<Vector2Int32>();
        for (int x = area.Left; x < area.Right; x++)
        {
            if ((x - area.Left) % 32 == 31) await doc.ReportProgressAsync(x - area.Left, area.Width);
            for (int y = area.Top; y < area.Bottom; y++)
            {
                var tile = world.Tiles[x, y];
                if (!edit.Includes(x, y) || Blocked(x, y) || options.ProtectSupports && (!options.TilesOnly || tile.IsActive) && Support(x, y)) continue;
                bool empty = !tile.IsActive && (options.CountLiquids || !tile.HasLiquid) &&
                    (options.CountWalls || tile.Wall == 0 && !tile.HasWire);
                if (options.Percent < 100 && (options.ChanceForAll || empty) && rng.Next(100) >= options.Percent) continue;
                positions.Add(new(x, y));
            }
        }

        for (int i = positions.Count - 1; i > 0; i--)
        {
            if (i % 32768 == 0) await doc.ReportProgressAsync(positions.Count - i, positions.Count);
            int j = rng.Next(i + 1);
            if (i == j) continue;
            var a = positions[i];
            var b = positions[j];
            var first = world.Tiles[a.X, a.Y];
            var second = world.Tiles[b.X, b.Y];
            if (options.TilesOnly)
            {
                var original = first;
                first.CopyForegroundFrom(second);
                second.CopyForegroundFrom(original);
            }
            else (first, second) = (second, first);
            edit.Set(a.X, a.Y, first);
            edit.Set(b.X, b.Y, second);
        }

        if (!options.TilesOnly && positions.Count > 1)
            foreach (var p in positions)
                if (p.X <= 20 || p.Y <= 20 || p.X >= world.TilesWide - 20 || p.Y >= world.TilesHigh - 20)
                {
                    var tile = world.Tiles[p.X, p.Y];
                    tile.BrickStyle = BrickStyle.Full;
                    edit.Set(p.X, p.Y, tile);
                }
    }

    public sealed record RandomOptions(int Seed, bool Selection, bool Undo, bool Walls,
        bool NoDisappearing, bool Dependent, bool Gravity);

    public static async Task RandomizeAsync(EditorSession doc, RandomOptions options)
    {
        using var operation = doc.EnterMutation();
        using var edit = new Edit(doc, EditorText.Get("plugin_randomizer_menu"), options.Selection, options.Undo);
        var world = doc.World;
        var area = edit.Area;
        Dictionary<ushort, ushort> Map(IEnumerable<int> ids)
        {
            var rng = new Random(options.Seed);
            var from = ids.Where(i => i >= 0).Select(i => (ushort)i).Distinct().ToArray();
            var to = from.ToArray();
            for (int i = to.Length - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (to[i], to[j]) = (to[j], to[i]);
            }
            return from.Zip(to).ToDictionary(pair => pair.First, pair => pair.Second);
        }

        var blocks = Map(WorldConfiguration.TileBricks.Select(t => t.Id)
            .Where(id => !options.NoDisappearing || id is not (127 or 504)));
        var walls = Map(WorldConfiguration.WallProperties.Select(w => w.Id).Where(id => id != 0));

        for (int x = area.Left; x < area.Right; x++)
        {
            if ((x - area.Left) % 32 == 31) await doc.ReportProgressAsync(x - area.Left, area.Width);
            for (int y = area.Top; y < area.Bottom; y++)
            {
                var tile = world.Tiles[x, y];
                if (tile.IsActive && blocks.TryGetValue(tile.Type, out var block)) tile.Type = block;
                if (options.Walls && walls.TryGetValue(tile.Wall, out var wall)) tile.Wall = wall;
                edit.Set(x, y, tile);
            }

            // Process from the attachment end so a long vine or cactus needs one pass.
            if (options.Dependent)
            {
                for (int y = area.Top; y < area.Bottom; y++)
                {
                    var tile = world.Tiles[x, y];
                    if (!tile.IsActive) continue;
                    int support = tile.Type switch
                    {
                        52 or 382 => 2, 205 => 199, 636 => 23, 115 => 109, 62 => 60,
                        528 => 70, 638 => 633, _ => -1
                    };
                    if (support < 0) continue;
                    if (y > 0 && world.Tiles[x, y - 1] is { IsActive: true } above &&
                        (above.Type == tile.Type || above.Type == support)) continue;
                    tile.Type = (ushort)support;
                    edit.Set(x, y, tile);
                }
                for (int y = area.Bottom - 1; y >= area.Top; y--)
                {
                    var tile = world.Tiles[x, y];
                    if (!tile.IsActive || tile.Type != 80) continue;
                    if (y + 1 < world.TilesHigh && world.Tiles[x, y + 1] is { IsActive: true, Type: 53 or 80 }) continue;
                    tile.Type = 53;
                    edit.Set(x, y, tile);
                }
            }
            if (!options.Gravity) continue;
            for (int y = area.Top; y < area.Bottom; y++)
            {
                var tile = world.Tiles[x, y];
                if (!tile.IsActive || y + 1 >= world.TilesHigh || world.Tiles[x, y + 1].IsActive) continue;
                if (tile.Type is 53 or 112 or 234 or 116 && y > 0 && world.Tiles[x, y - 1] is { IsActive: true, Type: 80 }) continue;
                tile.Type = tile.Type switch
                {
                    53 => 397, 112 => 398, 234 => 399, 116 => 402, 123 => 1, 224 => 161,
                    330 => 7, 331 => 9, 332 => 8, 333 => 169, _ => tile.Type
                };
                edit.Set(x, y, tile);
            }
        }
    }

    public static async Task<int> RemoveAsync(EditorSession doc, string block, string wall)
    {
        using var operation = doc.EnterMutation();
        using var edit = new Edit(doc, EditorText.Get("plugin_removetile_menu"), selection: true, undo: true);
        var area = edit.Area;
        var blocks = new HashSet<ushort>();
        var frames = new Dictionary<ushort, HashSet<Vector2Short>>();
        var walls = new HashSet<ushort>();
        var mods = doc.World.TwldData;
        var browser = string.IsNullOrWhiteSpace(block) ? null : doc.Sprites;
        static bool Match(string? name, string query) => name?.Contains(query, StringComparison.CurrentCultureIgnoreCase) == true;
        if (!string.IsNullOrWhiteSpace(block))
            foreach (var original in WorldConfiguration.TileProperties)
            {
                if (original.Id < 0 || (original.Id >= WorldConfiguration.TileCount &&
                    mods?.VirtualTileIdToMapIndex.ContainsKey((ushort)original.Id) != true)) continue;
                var tile = browser?.Tile((ushort)original.Id) ?? original;
                if (Match(tile.Name, block) || Match(tile.LocalizedName, block))
                    blocks.Add((ushort)tile.Id);
                else if (tile.IsFramed && tile.Frames != null)
                    foreach (var frame in tile.Frames.Where(f => Match(f.ToString(), block) ||
                                 Match(WorldConfiguration.GetLocalizedFrameName(tile, f), block)))
                    {
                        if (!frames.TryGetValue((ushort)tile.Id, out var set))
                            frames[(ushort)tile.Id] = set = [];
                        set.Add(frame.UV);
                    }
            }

        if (!string.IsNullOrWhiteSpace(wall))
            foreach (var prop in WorldConfiguration.WallProperties)
                if (prop.Id > 0 && (prop.Id < WorldConfiguration.WallCount ||
                    mods?.VirtualWallIdToMapIndex.ContainsKey((ushort)prop.Id) == true) &&
                    (Match(prop.Name, wall) || Match(prop.LocalizedName, wall))) walls.Add((ushort)prop.Id);

        // Saved frame edits and locked picker versions must resolve the same complete footprint.
        var sheets = browser?.AllSheets.Where(sheet => frames.ContainsKey(sheet.Tile)).ToDictionary(sheet => sheet.Tile) ?? [];
        var tiles = doc.World.Tiles;
        bool wallsOnly = blocks.Count == 0 && frames.Count == 0;
        int count = 0;
        for (int x = area.Left; x < area.Right; x++)
        {
            if ((x - area.Left) % 32 == 31) await doc.ReportProgressAsync(x - area.Left, area.Width);
            for (int y = area.Top; y < area.Bottom; y++)
            {
                if (!edit.Includes(x, y)) continue;
                bool removeWall = walls.Contains(tiles[x, y].Wall);
                if (wallsOnly && !removeWall) continue;
                var tile = tiles[x, y];
                bool removedTile = false;
                if (tile.IsActive && blocks.Contains(tile.Type))
                {
                    if (!WorldConfiguration.GetTileProperties(tile.Type).IsFramed || doc.World.GetAnchor(x, y) == new Vector2Int32(x, y)) count++;
                    tile.ClearTile();
                    removedTile = true;
                }
                else if (tile.IsActive && frames.TryGetValue(tile.Type, out var styles))
                {
                    var uv = tile.GetUV();
                    var origin = sheets.GetValueOrDefault(tile.Type)?.GetStyleFromUV(uv)?.UV ?? uv;
                    if (styles.Contains(origin))
                    {
                        if (origin == uv) count++;
                        tile.ClearTile();
                        removedTile = true;
                    }
                }

                if (removeWall)
                {
                    tile.Wall = 0;
                    tile.WallColor = 0;
                    count++;
                }
                else if (!removedTile) continue;
                edit.Set(x, y, tile);
            }
        }
        return count;
    }

    public static async Task OreAsync(EditorSession doc, IReadOnlyList<ushort> ores, bool selection,
        bool undo, bool ash, int seed)
    {
        if (ores.Count == 0) return;
        using var operation = doc.EnterMutation();
        using var edit = new Edit(doc, EditorText.Get("plugin_ore_title"), selection, undo);
        var area = edit.Area;
        var noise = new PerlinNoise(seed);
        var random = new Random(seed);
        var visited = new bool[area.Width, area.Height];
        var pending = new Stack<(int X, int Y)>();

        bool Eligible(int x, int y)
        {
            if (x < area.Left || x >= area.Right || y < area.Top || y >= area.Bottom) return false;
            if (!edit.Includes(x, y) || visited[x - area.Left, y - area.Top]) return false;
            visited[x - area.Left, y - area.Top] = true;
            var tile = doc.World.Tiles[x, y];
            if (!tile.IsActive || !(tile.Type is 0 or 1 or 25 or 53 or 59 or 112 or 116 or 117 or
                161 or 163 or 164 or 200 or 203 or 234 or 396 or 400 or 401 or 403 || ash && tile.Type == 57)) return false;

            float result = 0;
            float amplitude = 1;
            float frequency = .04f;
            for (int i = 0; i < 5; i++)
            {
                result += noise.Noise(x * frequency, y * frequency) * amplitude;
                amplitude *= .35f;
                frequency *= 2;
            }
            return result is > .6f and < .75f;
        }

        for (int x = area.Left; x < area.Right; x++)
        {
            if ((x - area.Left) % 16 == 15) await doc.ReportProgressAsync(x - area.Left, area.Width);
            for (int y = area.Top; y < area.Bottom; y++)
            {
                if (!Eligible(x, y)) continue;
                var id = ores[random.Next(ores.Count)];
                pending.Push((x, y));
                while (pending.TryPop(out var p))
                {
                    var tile = doc.World.Tiles[p.X, p.Y];
                    tile.Type = id;
                    edit.Set(p.X, p.Y, tile);
                    if (Eligible(p.X + 1, p.Y)) pending.Push((p.X + 1, p.Y));
                    if (Eligible(p.X - 1, p.Y)) pending.Push((p.X - 1, p.Y));
                    if (Eligible(p.X, p.Y + 1)) pending.Push((p.X, p.Y + 1));
                    if (Eligible(p.X, p.Y - 1)) pending.Push((p.X, p.Y - 1));
                }
            }
        }
    }
}
