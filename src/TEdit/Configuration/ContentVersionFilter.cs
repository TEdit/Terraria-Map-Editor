using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using TEdit.Geometry;
using TEdit.Terraria;
using TEdit.Terraria.DataModel;
using TEdit.Terraria.Objects;

namespace TEdit.Configuration;

/// <summary>
/// Hides picker content (tiles, walls, items, sprite styles) that does not exist in the
/// Terraria version chosen in Settings > "Content version". Display filtering only: world
/// data, rendering and saving are untouched.
///
/// Source of truth is versions.json (the same per-version MaxTileId / MaxWallId / MaxItemId
/// TEdit uses when saving to older versions). IDs above the chosen version's limit are hidden.
/// Mod content (IDs above the latest vanilla limit) is always shown.
///
/// Sprite styles need one extra step, because newer updates also added styles to old tile IDs
/// (e.g. new doors in tile 10). versions.json has no per-style data, so a style is dated by the
/// item that places it: if its name only matches items newer than the chosen version, it is
/// hidden. An old tile never loses every style (Demon/Crimson Altar gained items in 1.4.5 but
/// the tile is ancient).
/// </summary>
public static class ContentVersionFilter
{
    public const string Latest = "Latest";

    /// <summary>Setting key: use the save version of the currently open world (everything when none is open).</summary>
    public const string MatchWorld = "World";

    /// <summary>
    /// Choices shown in Settings. Add a game version string from versions.json to offer it.
    /// 1.4.4.9 / 1.4.3.6 / 1.3.5.3 are the tModLoader 1.4.4 / 1.4.3 / 1.3 bases; 1.2.4.1 is the last 1.2.
    /// </summary>
    public static readonly ContentVersionChoice[] Options =
    [
        new(Latest),
        new(MatchWorld),
        new("1.4.4.9"),
        new("1.4.3.6"),
        new("1.3.5.3"),
        new("1.2.4.1"),
    ];

    /// <summary>Raised on the UI thread after the effective version changes.</summary>
    public static event Action? Changed;

    private static uint? _openWorldVersion;

    /// <summary>Tests set this to pick a version without reading or writing the user's settings file.</summary>
    internal static string? SelectedVersionOverride { get; set; }

    private static string SelectedVersion => SelectedVersionOverride ?? UserSettingsService.Current.ContentVersion;

    private static readonly Regex TrailingParenthetical = new(@"\s*\(.*?\)\s*$", RegexOptions.Compiled);

    private static bool _built;
    private static bool _isLatest = true;
    private static int _maxTileId;
    private static int _maxWallId;
    private static int _maxItemId;
    private static int _latestMaxTileId;
    private static int _latestMaxWallId;
    private static int _latestMaxItemId;
    private static readonly HashSet<(int Tile, Vector2Short UV)> _hiddenStyles = [];

    public static bool IsActive
    {
        get
        {
            EnsureBuilt();
            return !_isLatest;
        }
    }

    /// <summary>Call after UserSettings.ContentVersion changes.</summary>
    public static void Reset()
    {
        _built = false;
        Changed?.Invoke();
    }

    /// <summary>Call when a world is opened or closed (null). Only matters in "Match open world" mode.</summary>
    public static void SetOpenWorldVersion(uint? saveVersion)
    {
        if (_openWorldVersion == saveVersion)
        {
            return;
        }

        _openWorldVersion = saveVersion;

        bool followsWorld = string.Equals(SelectedVersion, MatchWorld, StringComparison.OrdinalIgnoreCase);

        if (!followsWorld)
        {
            return;
        }

        // Worlds can finish loading off the UI thread; picker views must refresh on it.
        var dispatcher = System.Windows.Application.Current?.Dispatcher;

        if (dispatcher != null && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(Reset);
        }
        else
        {
            Reset();
        }
    }

    public static bool IsTileAllowed(int id)
    {
        EnsureBuilt();

        if (_isLatest || id < 0)
        {
            return true;
        }

        bool isModTile = id > _latestMaxTileId;
        return isModTile || id <= _maxTileId;
    }

    public static bool IsWallAllowed(int id)
    {
        EnsureBuilt();

        if (_isLatest || id < 0)
        {
            return true;
        }

        bool isModWall = id > _latestMaxWallId;
        return isModWall || id <= _maxWallId;
    }

    public static bool IsItemAllowed(int id)
    {
        EnsureBuilt();

        // Negative IDs are vanilla's legacy "net ID" item variants (e.g. Copper Shortsword -15): all ancient.
        if (_isLatest || id < 0)
        {
            return true;
        }

        bool isModItem = id > _latestMaxItemId;
        return isModItem || id <= _maxItemId;
    }

    public static bool IsSpriteStyleAllowed(int tileId, Vector2Short uv)
    {
        if (!IsTileAllowed(tileId))
        {
            return false;
        }

        return _isLatest || !_hiddenStyles.Contains((tileId, uv));
    }

    /// <summary>Type-dispatching check for generic picker controls. Unknown types are allowed.</summary>
    public static bool IsAllowed(object? item)
    {
        switch (item)
        {
            case TileProperty tile:
                return IsTileAllowed(tile.Id);
            case WallProperty wall:
                return IsWallAllowed(wall.Id);
            case ItemProperty itemProperty:
                return IsItemAllowed(itemProperty.Id);
            // Equipment pickers (armor, accessories, dyes, food, racks...) bind Dictionary<int, ItemProperty>.
            case KeyValuePair<int, ItemProperty> itemEntry:
                return IsItemAllowed(itemEntry.Key);
            case SpriteItem style:
                return IsSpriteStyleAllowed(style.Tile, style.UV);
            case SpriteSheet sheet:
                return IsTileAllowed(sheet.Tile);
            default:
                return true;
        }
    }

    private static void EnsureBuilt()
    {
        if (_built)
        {
            return;
        }

        var versions = WorldConfiguration.SaveConfiguration;

        // Data not loaded yet (early startup): show everything, and retry on the next call.
        if (versions == null)
        {
            _isLatest = true;
            return;
        }

        _built = true;

        SaveVersionData latest = versions.GetData(versions.GetMaxVersion());
        _latestMaxTileId = latest.MaxTileId;
        _latestMaxWallId = latest.MaxWallId;
        _latestMaxItemId = latest.MaxItemId;
        _hiddenStyles.Clear();

        string selected = SelectedVersion;
        _isLatest = string.IsNullOrWhiteSpace(selected) || string.Equals(selected, Latest, StringComparison.OrdinalIgnoreCase);

        if (_isLatest)
        {
            return;
        }

        SaveVersionData target;

        try
        {
            if (string.Equals(selected, MatchWorld, StringComparison.OrdinalIgnoreCase))
            {
                // No world open: nothing to match, so show everything.
                if (_openWorldVersion == null)
                {
                    _isLatest = true;
                    return;
                }

                target = versions.GetData(_openWorldVersion.Value);
            }
            else
            {
                target = versions.GetDataForGameVersion(selected);
            }
        }
        catch (Exception ex)
        {
            ErrorLogging.LogWarn($"Content version '{selected}' not found in versions.json; showing all content. {ex.Message}");
            _isLatest = true;
            return;
        }

        // A world from the newest version (or newer than TEdit knows) needs no filtering.
        bool targetIsLatest = target.MaxTileId >= _latestMaxTileId
            && target.MaxWallId >= _latestMaxWallId
            && target.MaxItemId >= _latestMaxItemId;

        if (targetIsLatest)
        {
            _isLatest = true;
            return;
        }

        _maxTileId = target.MaxTileId;
        _maxWallId = target.MaxWallId;
        _maxItemId = target.MaxItemId;

        BuildHiddenStyles();
    }

    // Marks sprite styles of still-existing tiles whose placing item is newer than the target version.
    private static void BuildHiddenStyles()
    {
        var oldItemNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var newItemNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in WorldConfiguration.ItemProperties)
        {
            bool isModItem = item.Id > _latestMaxItemId;

            if (isModItem || string.IsNullOrEmpty(item.Name))
            {
                continue;
            }

            if (item.Id <= _maxItemId)
            {
                oldItemNames.Add(item.Name);
            }
            else
            {
                newItemNames.Add(item.Name);
            }
        }

        foreach (var tile in WorldConfiguration.TileProperties)
        {
            if (tile.Id < 0 || tile.Id > _maxTileId || tile.Frames == null || tile.Frames.Count == 0)
            {
                continue;
            }

            var newStyleUVs = new List<Vector2Short>();

            foreach (var frame in tile.Frames)
            {
                if (IsNewStyleName(frame.Name, oldItemNames, newItemNames))
                {
                    newStyleUVs.Add(frame.UV);
                }
            }

            // Every style "new" means the tile itself predates its items (Altars) - keep them all.
            bool wouldHideWholeTile = newStyleUVs.Count == tile.Frames.Count;

            if (wouldHideWholeTile)
            {
                continue;
            }

            foreach (var uv in newStyleUVs)
            {
                _hiddenStyles.Add((tile.Id, uv));
            }
        }
    }

    // A style is "new" if its exact name matches only newer items. The name minus a trailing "(...)" is a
    // fallback for names that match no item at all - checked second, or "Music Box (Aether)" would count as
    // the ancient "Music Box".
    private static bool IsNewStyleName(string? name, HashSet<string> oldItemNames, HashSet<string> newItemNames)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        if (oldItemNames.Contains(name))
        {
            return false;
        }

        if (newItemNames.Contains(name))
        {
            return true;
        }

        string baseName = TrailingParenthetical.Replace(name, string.Empty).Trim();
        return newItemNames.Contains(baseName) && !oldItemNames.Contains(baseName);
    }
}

/// <summary>
/// One entry in the Settings "Content version" combo box. Key is what UserSettings stores
/// ("Latest", "World" or a game version like "1.4.4.9"); ToString is the shown label.
/// Record equality lets the combo box match a freshly built choice to the stored key.
/// </summary>
public sealed record ContentVersionChoice(string Key)
{
    public override string ToString()
    {
        if (string.Equals(Key, ContentVersionFilter.Latest, StringComparison.OrdinalIgnoreCase))
        {
            return Properties.Language.settings_content_version_latest;
        }

        if (string.Equals(Key, ContentVersionFilter.MatchWorld, StringComparison.OrdinalIgnoreCase))
        {
            return Properties.Language.settings_content_version_world;
        }

        return Key;
    }
}
