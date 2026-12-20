using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using TEdit.Common;
using TEdit.Terraria.DataModel;
using TEdit.Terraria.Loaders;
using TEdit.Terraria.Objects;

namespace TEdit.Terraria;

public class TerrariaDataStore
{
    private static TerrariaDataStore? _instance;
    private static readonly object _initLock = new();

    public static TerrariaDataStore Instance
    {
        get
        {
            if (_instance == null)
                throw new InvalidOperationException("TerrariaDataStore has not been initialized. Call Initialize() first.");
            return _instance;
        }
    }

    // Collections (for UI binding) - using *Property types directly
    public ObservableCollection<TileProperty> Tiles { get; } = [];
    public ObservableCollection<TileProperty> TileBricks { get; } = [];
    public ObservableCollection<WallProperty> Walls { get; } = [];
    public ObservableCollection<ItemProperty> Items { get; } = [];
    public ObservableCollection<PaintProperty> Paints { get; } = [];
    public ObservableCollection<ChestProperty> Chests { get; } = [];
    public ObservableCollection<SignProperty> Signs { get; } = [];

    // Indexed lookups
    public Dictionary<int, TileProperty> TileById { get; } = new();
    public Dictionary<int, ItemProperty> ItemById { get; } = new();
    public Dictionary<string, int> NpcIdByName { get; } = new();
    public Dictionary<int, string> NpcNameById { get; } = new();
    public Dictionary<int, NpcData> NpcById { get; } = new();
    public Dictionary<byte, string> PrefixById { get; } = new();
    public Dictionary<string, TEditColor> GlobalColors { get; } = new();
    public Dictionary<string, SecretSeedProperty> SecretSeedByCode { get; } = new();

    // Category dictionaries (for UI dropdowns)
    public Dictionary<int, ItemProperty> ArmorHeadItems { get; } = new();
    public Dictionary<int, ItemProperty> ArmorBodyItems { get; } = new();
    public Dictionary<int, ItemProperty> ArmorLegsItems { get; } = new();
    public Dictionary<int, ItemProperty> FoodItems { get; } = new();
    public Dictionary<int, ItemProperty> CritterItems { get; } = new();
    public Dictionary<int, ItemProperty> KiteItems { get; } = new();
    public Dictionary<int, ItemProperty> AccessoryItems { get; } = new();
    public Dictionary<int, ItemProperty> MountItems { get; } = new();
    public Dictionary<int, ItemProperty> DyeItems { get; } = new();
    public Dictionary<int, ItemProperty> RackableItems { get; } = new();
    public Dictionary<int, string> TallyNames { get; } = new();

    // Reverse lookups: tile/wall ID → first item ID that places it
    public Dictionary<int, int> TileItemLookup { get; } = new();
    public Dictionary<int, int> WallItemLookup { get; } = new();

    // Dye color lookup (item ID → static tint color)
    public Dictionary<int, DyeProperty> DyeColorById { get; } = new();

    // Angler Quest fish
    public List<AnglerQuestProperty> AnglerQuests { get; } = new();

    // Christmas tree decorations (V bit-field value → item)
    public List<XmasDecoProperty> XmasStarToppers { get; } = new();
    public List<XmasDecoProperty> XmasGarlands { get; } = new();
    public List<XmasDecoProperty> XmasBulbs { get; } = new();
    public List<XmasDecoProperty> XmasLights { get; } = new();

    // Localization
    public DataModel.LocalizationData? Localization { get; private set; }
    public string CurrentLocale { get; private set; } = "en-US";

    // Version management
    public DataModel.SaveVersionManager? VersionManager { get; private set; }
    public BestiaryNpcConfiguration? Bestiary { get; private set; }
    public DataModel.MorphConfiguration? Morphs { get; private set; }
    public DataModel.MorphConfiguration? DestructiveMorphs { get; private set; }
    public DataModel.BackgroundStyleConfiguration? BackgroundStyles { get; private set; }

    // Prefix data for key resolution during localization
    private List<PrefixData> _prefixDataList = [];
    private readonly Dictionary<string, string> _itemKeyByName = new(StringComparer.OrdinalIgnoreCase);

    // Bestiary-derived lookups
    public Dictionary<int, BestiaryNpcData> BestiaryNpcById { get; } = new();
    public Dictionary<string, BestiaryNpcData> BestiaryNpcByBestiaryId { get; } = new();
    public List<string> BestiaryTalkedIDs { get; } = [];
    public List<string> BestiaryNearIDs { get; } = [];
    public List<string> BestiaryKilledIDs { get; } = [];

    // Version-dependent limits
    public int TileCount { get; private set; } = 753;  // MaxTileId (752) + 1
    public int WallCount { get; private set; } = 367;  // MaxWallId (366) + 1
    public int MaxNpcId { get; private set; } = 697;   // MaxNpcId  (696) + 1
    public bool[] TileFrameImportant { get; private set; } = [];

    /// <summary>
    /// Initialize the data store from embedded resources or a filesystem data path.
    /// </summary>
    public static TerrariaDataStore Initialize(string? dataPath = null, string locale = "en-US")
    {
        lock (_initLock)
        {
            var store = new TerrariaDataStore();
            store.LoadAll(dataPath);
            store.LoadLocalization(locale, dataPath);
            _instance = store;
            return store;
        }
    }

    /// <summary>
    /// Initialize the data store from pre-loaded data (for testing).
    /// </summary>
    public static TerrariaDataStore InitializeFrom(
        List<TileProperty>? tiles = null,
        List<WallProperty>? walls = null,
        List<ItemProperty>? items = null,
        List<NpcData>? npcs = null,
        List<PaintProperty>? paints = null,
        List<PrefixData>? prefixes = null,
        List<GlobalColorEntry>? globalColors = null)
    {
        lock (_initLock)
        {
            var store = new TerrariaDataStore();
            if (tiles != null) store.PopulateTiles(tiles);
            if (walls != null) store.PopulateWalls(walls);
            if (items != null) store.PopulateItems(items);
            if (npcs != null) store.PopulateNpcs(npcs);
            if (paints != null) store.PopulatePaints(paints);
            if (prefixes != null) store.PopulatePrefixes(prefixes);
            if (globalColors != null) store.PopulateGlobalColors(globalColors);
            store.RebuildFrameImportant();
            _instance = store;
            return store;
        }
    }

    /// <summary>
    /// Reset the singleton (primarily for testing).
    /// </summary>
    public static void Reset()
    {
        lock (_initLock)
        {
            _instance = null;
        }
    }

    private void LoadAll(string? dataPath)
    {
        // Load tiles directly to TileProperty
        try
        {
            var tiles = JsonDataLoader.LoadListFromResource("tiles.json", TerrariaJsonContext.Shared.ListTileProperty, dataPath);
            PopulateTiles(tiles);
        }
        catch (FileNotFoundException) { /* optional file */ }

        // Load walls directly to WallProperty
        try
        {
            var walls = JsonDataLoader.LoadListFromResource("walls.json", TerrariaJsonContext.Shared.ListWallProperty, dataPath);
            PopulateWalls(walls);
        }
        catch (FileNotFoundException) { }

        // Load items directly to ItemProperty
        try
        {
            var items = JsonDataLoader.LoadListFromResource("items.json", TerrariaJsonContext.Shared.ListItemProperty, dataPath);
            PopulateItems(items);
        }
        catch (FileNotFoundException) { }

        // Load NPCs (still uses NpcData as it's simple)
        try
        {
            var npcs = JsonDataLoader.LoadListFromResource("npcs.json", TerrariaJsonContext.Shared.ListNpcData, dataPath);
            PopulateNpcs(npcs);
        }
        catch (FileNotFoundException) { }

        // Load paints directly to PaintProperty
        try
        {
            var paints = JsonDataLoader.LoadListFromResource("paints.json", TerrariaJsonContext.Shared.ListPaintProperty, dataPath);
            PopulatePaints(paints);
        }
        catch (FileNotFoundException) { }

        // Load prefixes
        try
        {
            var prefixes = JsonDataLoader.LoadListFromResource("prefixes.json", TerrariaJsonContext.Shared.ListPrefixData, dataPath);
            PopulatePrefixes(prefixes);
        }
        catch (FileNotFoundException) { }

        // Load global colors
        try
        {
            var colors = JsonDataLoader.LoadListFromResource("globalColors.json", TerrariaJsonContext.Shared.ListGlobalColorEntry, dataPath);
            PopulateGlobalColors(colors);
        }
        catch (FileNotFoundException) { }

        // Load version manager
        try
        {
            using var stream = JsonDataLoader.GetDataStream("versions.json", dataPath);
            VersionManager = DataModel.SaveVersionManager.Load(stream);
        }
        catch (FileNotFoundException) { }

        // Load bestiary
        try
        {
            var bestiary = JsonDataLoader.LoadFromResource("bestiaryNpcs.json", TerrariaJsonContext.Shared.BestiaryNpcConfiguration, dataPath);
            PopulateBestiary(bestiary);
        }
        catch (FileNotFoundException) { }

        // Load morph configuration
        try
        {
            using var stream = JsonDataLoader.GetDataStream("morphBiomes.json", dataPath);
            Morphs = DataModel.MorphConfiguration.Load(stream);
        }
        catch (FileNotFoundException) { }

        // Keep the original broad profile intact for explicit biome generation.
        // Safe conversion uses the independently validated morphBiomes.json profile.
        try
        {
            using var stream = JsonDataLoader.GetDataStream("morphBiomes.generate.json", dataPath);
            DestructiveMorphs = DataModel.MorphConfiguration.Load(stream);
        }
        catch (FileNotFoundException)
        {
            DestructiveMorphs = Morphs;
        }

        // Load background styles
        try
        {
            using var stream = JsonDataLoader.GetDataStream("backgroundStyles.json", dataPath);
            BackgroundStyles = DataModel.BackgroundStyleConfiguration.Load(stream);
        }
        catch (FileNotFoundException) { }

        // Load dye color data
        try
        {
            var dyes = JsonDataLoader.LoadListFromResource("dyes.json", TerrariaJsonContext.Shared.ListDyeProperty, dataPath);
            PopulateDyes(dyes);
        }
        catch (FileNotFoundException) { }

        // Load secret seed codes
        try
        {
            var secretSeeds = JsonDataLoader.LoadListFromResource("secretSeeds.json", TerrariaJsonContext.Shared.ListSecretSeedProperty, dataPath);
            PopulateSecretSeeds(secretSeeds);
        }
        catch (FileNotFoundException) { }

        ResolveRarityColors();
        RebuildFrameImportant();
    }

    private void ResolveRarityColors()
    {
        foreach (var item in Items)
        {
            if (GlobalColors.TryGetValue("Rarity_" + item.Rarity, out var color))
                item.RarityColor = color;
        }
    }

    internal void PopulateTiles(List<TileProperty> tiles)
    {
        Tiles.Clear();
        TileBricks.Clear();
        TileById.Clear();

        // Add air brick first
        TileBricks.Add(new TileProperty { Id = -1, Name = "Air", Color = TEditColor.Transparent });

        foreach (var tile in tiles)
        {
            Tiles.Add(tile);
            TileById[tile.Id] = tile;

            if (!tile.IsFramed)
            {
                TileBricks.Add(tile);
            }
        }

        // Derive chests and signs from tile frame data
        var chests = TileDataLoader.DeriveChests(tiles);
        Chests.Clear();
        foreach (var chest in chests)
            Chests.Add(chest);

        var signs = TileDataLoader.DeriveSigns(tiles);
        Signs.Clear();
        foreach (var sign in signs)
            Signs.Add(sign);
    }

    internal void PopulateWalls(List<WallProperty> walls)
    {
        Walls.Clear();
        foreach (var wall in walls)
            Walls.Add(wall);
    }

    internal void PopulateItems(List<ItemProperty> items)
    {
        Items.Clear();
        ItemById.Clear();
        ArmorHeadItems.Clear();
        ArmorBodyItems.Clear();
        ArmorLegsItems.Clear();
        FoodItems.Clear();
        CritterItems.Clear();
        KiteItems.Clear();
        AccessoryItems.Clear();
        MountItems.Clear();
        DyeItems.Clear();
        RackableItems.Clear();
        TallyNames.Clear();
        TileItemLookup.Clear();
        WallItemLookup.Clear();

        foreach (var item in items)
        {
            Items.Add(item);
            ItemById[item.Id] = item;

            if (item.Tally > 0) TallyNames[item.Tally] = item.Name;
            if (item.Head.HasValue) ArmorHeadItems[item.Id] = item;
            if (item.Body.HasValue) ArmorBodyItems[item.Id] = item;
            if (item.Legs.HasValue) ArmorLegsItems[item.Id] = item;
            if (item.IsRackable) RackableItems[item.Id] = item;
            if (item.IsFood) FoodItems[item.Id] = item;
            if (item.IsCritter) CritterItems[item.Id] = item;
            if (item.IsKite) KiteItems[item.Id] = item;
            if (item.IsAccessory) AccessoryItems[item.Id] = item;
            if (item.IsMount) MountItems[item.Id] = item;
            if (DyeColorById.ContainsKey(item.Id)) DyeItems[item.Id] = item;

            // Build reverse lookups: tile/wall → first item that places it
            if (item.CreateTile.HasValue && !TileItemLookup.ContainsKey(item.CreateTile.Value))
                TileItemLookup[item.CreateTile.Value] = item.Id;
            if (item.CreateWall.HasValue && !WallItemLookup.ContainsKey(item.CreateWall.Value))
                WallItemLookup[item.CreateWall.Value] = item.Id;
        }
        PopulateAnglerQuests();
        PopulateXmasDecorations();
    }

    internal void PopulateDyes(List<DyeProperty> dyes)
    {
        DyeColorById.Clear();
        foreach (var dye in dyes)
            DyeColorById[dye.ItemId] = dye;

        DyeItems.Clear();
        foreach (var item in Items)
            if (DyeColorById.ContainsKey(item.Id)) DyeItems[item.Id] = item;
    }

    internal void PopulateSecretSeeds(List<SecretSeedProperty> secretSeeds)
    {
        SecretSeedByCode.Clear();
        foreach (var seed in secretSeeds)
            SecretSeedByCode[Regex.Replace(seed.Code.ToLower(), "[^a-z0-9]+", "")] = seed;
    }

    /// <summary>
    /// Item IDs for Angler quests, matching Terraria.Main.anglerQuestItemNetIDs (0..38: 2450..2488, 39: 4393, 40: 4394).
    /// </summary>
    private static readonly int[] AnglerQuestItemIds = [.. Enumerable.Range(2450, 39), 4393, 4394];

    internal void PopulateAnglerQuests()
    {
        AnglerQuests.Clear();
        for (int i = 0; i < AnglerQuestItemIds.Length; i++)
        {
            int itemId = AnglerQuestItemIds[i];
            ItemById.TryGetValue(itemId, out var item);
            AnglerQuests.Add(new AnglerQuestProperty
            {
                QuestId = i,
                ItemId = itemId,
                Item = item
            });
        }
    }

    // Christmas tree decorations. The tree tile packs all four slots into V:
    // star (bits 0-2), garland (bits 3-5), bulb (bits 6-9) and lights (bits 10-13).
    // Slot value 0 means "none"; the rest map to items by a fixed offset.
    private const int XmasStarItemOffset = 1873;    // V 1..4  → 1874..1877
    private const int XmasGarlandItemOffset = 1877; // V 1..6  → 1878..1883
    private const int XmasBulbItemOffset = 1883;    // V 1..11 → 1884..1894
    private const int XmasLightItemOffset = 1894;   // V 1..11 → 1895..1905

    internal void PopulateXmasDecorations()
    {
        PopulateXmasList(XmasStarToppers, XmasStarItemOffset, 4);
        PopulateXmasList(XmasGarlands, XmasGarlandItemOffset, 6);
        PopulateXmasList(XmasBulbs, XmasBulbItemOffset, 11);
        PopulateXmasList(XmasLights, XmasLightItemOffset, 11);

        void PopulateXmasList(List<XmasDecoProperty> list, int itemOffset, int maxValue)
        {
            list.Clear();
            // Value 0 ("none") is supplied by the XAML as a localized placeholder,
            // so the data list only carries real decoration items.
            for (int value = 1; value <= maxValue; value++)
            {
                int itemId = itemOffset + value;
                ItemById.TryGetValue(itemId, out var item);
                list.Add(new XmasDecoProperty
                {
                    Value = value,
                    ItemId = itemId,
                    Item = item
                });
            }
        }
    }

    internal void PopulateNpcs(List<NpcData> npcs)
    {
        NpcIdByName.Clear();
        NpcNameById.Clear();
        NpcById.Clear();

        foreach (var npc in npcs)
        {
            NpcIdByName[npc.Name] = npc.Id;
            NpcNameById[npc.Id] = npc.Name;
            NpcById[npc.Id] = npc;
        }
    }

    internal void PopulatePaints(List<PaintProperty> paints)
    {
        Paints.Clear();
        foreach (var paint in paints)
            Paints.Add(paint);
    }

    internal void PopulatePrefixes(List<PrefixData> prefixes)
    {
        PrefixById.Clear();
        _prefixDataList = prefixes;
        foreach (var prefix in prefixes)
            PrefixById[(byte)prefix.Id] = prefix.Name;
    }

    internal void PopulateGlobalColors(List<GlobalColorEntry> colors)
    {
        GlobalColors.Clear();
        foreach (var entry in colors)
            GlobalColors[entry.Name] = entry.Color;
    }

    internal void PopulateBestiary(BestiaryNpcConfiguration bestiary)
    {
        Bestiary = bestiary;
        BestiaryNpcById.Clear();
        BestiaryNpcByBestiaryId.Clear();
        BestiaryTalkedIDs.Clear();
        BestiaryNearIDs.Clear();
        BestiaryKilledIDs.Clear();

        foreach (var npc in bestiary.NpcData)
        {
            BestiaryNpcById[npc.Id] = npc;
            BestiaryNpcByBestiaryId[npc.BestiaryId] = npc;

            if (npc.CanTalk) BestiaryTalkedIDs.Add(npc.BestiaryId);
            if (npc.IsCritter) BestiaryNearIDs.Add(npc.BestiaryId);
            if (npc.IsKillCredit) BestiaryKilledIDs.Add(npc.BestiaryId);
        }
    }

    public void LoadLocalization(string locale, string? dataPath = null)
    {
        CurrentLocale = locale;

        if (locale == "en-US")
        {
            Localization = null;
            return;
        }

        var data = Loaders.LocalizationLoader.LoadLocalization(locale, dataPath);
        Localization = data;
        ApplyLocalization(data);
    }

    private void ApplyLocalization(DataModel.LocalizationData data)
    {
        // Frame style / variant names arrive as display names; index item name -> key so they can resolve back.
        _itemKeyByName.Clear();
        foreach (var item in Items)
            if (!string.IsNullOrEmpty(item.Name) && !string.IsNullOrEmpty(item.Key))
                _itemKeyByName.TryAdd(item.Name, item.Key);

        // Build key→object lookups from the Key property on each model
        var itemsByKey = Items
            .Where(i => i.Key != null)
            .ToDictionary(i => i.Key!);
        var tilesByKey = Tiles
            .Where(t => t.Key != null)
            .ToDictionary(t => t.Key!);
        var wallsByKey = Walls
            .Where(w => w.Key != null)
            .ToDictionary(w => w.Key!);
        var npcsByKey = NpcById.Values
            .Where(n => n.Key != null)
            .ToDictionary(n => n.Key!);
        var prefixKeyToId = _prefixDataList
            .Where(p => p.Key != null)
            .ToDictionary(p => p.Key!, p => (byte)p.Id);

        // Display only: Name stays the English identity.
        foreach (var kv in data.Items)
            if (itemsByKey.TryGetValue(kv.Key, out var item))
                item.LocalizedName = kv.Value;

        // Apply tile names
        foreach (var kv in data.Tiles)
            if (tilesByKey.TryGetValue(kv.Key, out var tile))
                tile.LocalizedName = kv.Value;

        // Fallback for tiles not covered by data.Tiles
        foreach (var tile in Tiles)
        {
            if (tile.Key != null && data.Tiles.ContainsKey(tile.Key))
                continue;

            // A tile's key matching an item key names the same thing (e.g. DirtBlock). Category tiles
            // (Platforms, Herbs, Gems, ...) are placed by many items, so "the first placing item" is not
            // a valid name for them; those keep their English name until the locale data names them.
            // TEdit's frame_text_* resources are that naming data.
            if (tile.Key != null && data.Items.TryGetValue(tile.Key, out var tileName))
                tile.LocalizedName = tileName;
            else if (LocalizationUiLabels.Get(LocalizationUiLabels.FrameTextPrefix + tile.Name) is { } categoryName
                     && categoryName != tile.Name)
                tile.LocalizedName = categoryName;
        }

        // Apply wall names
        foreach (var kv in data.Walls)
            if (wallsByKey.TryGetValue(kv.Key, out var wall))
                wall.LocalizedName = kv.Value;

        // Fallback for walls not covered by data.Walls
        foreach (var wall in Walls)
        {
            if (wall.Key == null || data.Walls.ContainsKey(wall.Key))
                continue;

            if (data.Items.TryGetValue(wall.Key, out var wallName))
                wall.LocalizedName = wallName;
            else if (data.Items.TryGetValue(wall.Key + "Wall", out var wallNameWall))
                wall.LocalizedName = wallNameWall;
            // Walls the game's own language files never name come from TEdit's UI resources.
            else if (wall.Key == "None" && LocalizationUiLabels.Get(LocalizationUiLabels.WallSky) is { } sky)
                wall.LocalizedName = sky;
            else if (wall.Key == "UnbreakableBlockWall" && LocalizationUiLabels.Get(LocalizationUiLabels.WallUnbreakable) is { } unbreakable)
                wall.LocalizedName = unbreakable;
            else if (GetPlacingItemName(WallItemLookup, wall.Id) is { } itemName)
                wall.LocalizedName = itemName;
        }

        // Natural/unused variants have no game name; reuse the base wall's name + a TEdit UI marker.
        if (LocalizationUiLabels.Get(LocalizationUiLabels.WallNaturalFormat) is { } naturalFormat
            && LocalizationUiLabels.Get(LocalizationUiLabels.WallUnusedFormat) is { } unusedFormat)
        {
            var baseLocalizedByName = new Dictionary<string, string>();
            foreach (var wall in Walls)
                baseLocalizedByName.TryAdd(wall.Name, wall.LocalizedName);

            foreach (var wall in Walls)
            {
                string format;
                if (wall.Name.EndsWith(" (natural)", StringComparison.Ordinal))
                    format = naturalFormat;
                else if (wall.Name.EndsWith(" (unused)", StringComparison.Ordinal))
                    format = unusedFormat;
                else
                    continue;

                var baseEnglish = wall.Name[..wall.Name.LastIndexOf('(')].TrimEnd();
                if (baseLocalizedByName.TryGetValue(baseEnglish, out var baseLocalized) && baseLocalized != baseEnglish)
                    wall.LocalizedName = FormatOrFallback(format, baseLocalized, wall.Name);
            }
        }

        // Apply paint names. Paint 0 ("None") is not a game item, so it comes from TEdit's UI resources.
        foreach (var paint in Paints)
        {
            if (paint.Key == null)
            {
                // Legacy Illuminant (PaintID 31): no item carries it, but old worlds still store it.
                if (LocalizationUiLabels.Get(LocalizationUiLabels.FrameTextPrefix + paint.Name) is { } legacyPaint)
                    paint.LocalizedName = legacyPaint;
                continue;
            }

            if (data.Items.TryGetValue(paint.Key, out var paintName))
                paint.LocalizedName = paintName;
            else if (paint.Key == "None" && LocalizationUiLabels.Get(LocalizationUiLabels.PaintNone) is { } paintNone)
                paint.LocalizedName = paintNone;
        }

        // Apply bestiary NPC names
        if (Bestiary != null)
        {
            foreach (var npc in Bestiary.NpcData)
            {
                if (data.Npcs.TryGetValue(npc.BestiaryId, out var localizedName))
                {
                    npc.LocalizedName = localizedName;
                }
            }
        }

        // Display only: NpcIdByName / NpcNameById stay English for saves and scripts.
        foreach (var kv in data.Npcs)
            if (npcsByKey.TryGetValue(kv.Key, out var npc))
                npc.LocalizedName = kv.Value;

        // Apply prefix names
        foreach (var kv in data.Prefixes)
            if (prefixKeyToId.TryGetValue(kv.Key, out var id))
                PrefixById[id] = kv.Value;
    }

    /// <summary>Gets the display name of the item that places a tile or wall, if any.</summary>
    private string? GetPlacingItemName(Dictionary<int, int> lookup, int tileOrWallId) =>
        lookup.TryGetValue(tileOrWallId, out var itemId) && ItemById.TryGetValue(itemId, out var item)
            ? item.LocalizedName
            : null;

    private void RebuildFrameImportant()
    {
        var count = TileCount;
        var arr = new bool[count];
        var limit = Math.Min(count, Tiles.Count);
        for (int i = 0; i < limit; i++)
            arr[Tiles[i].Id] = Tiles[i].IsFramed;

        TileFrameImportant = arr;
    }

    /// <summary>
    /// Update limits for a specific world version.
    /// </summary>
    public void ApplyWorldVersion(uint worldVersion)
    {
        if (VersionManager == null) return;

        var data = VersionManager.GetData(worldVersion);
        TileCount = data.MaxTileId + 1;
        WallCount = data.MaxWallId + 1;
        MaxNpcId = data.MaxNpcId + 1;
        RebuildFrameImportant();
    }

    /// <summary>Gets the localized name of a frame anchor (e.g. "Left") from TEdit's UI resources.</summary>
    public string GetLocalizedAnchor(FrameAnchor anchor) =>
        LocalizationUiLabels.Get(LocalizationUiLabels.AnchorPrefix + anchor) ?? anchor.ToString();

    private static string FormatOrFallback(string format, string value, string fallback)
    {
        try
        {
            return string.Format(format, value);
        }
        catch (FormatException)
        {
            return fallback;
        }
    }

    /// <summary>
    /// Resolves a sprite-style / biome-variant label from game data: item name, then tile name,
    /// falling back to the original (English) name when unmatched.
    /// </summary>
    public string GetLocalizedSpriteStyle(string name) =>
        Localization is { } loc ? ResolveStyleName(loc, name) : ResolveFrameText(name) ?? name;

    private string ResolveStyleName(LocalizationData loc, string name)
    {
        if (string.IsNullOrEmpty(name))
            return name;

        if (ResolveItemName(loc, name) is { } itemName)
            return itemName;
        if (loc.Tiles.TryGetValue(name, out var tileName))
            return tileName;
        if (ResolveFrameText(name) is { } frameText)
            return frameText;

        return name;
    }

    /// <summary>
    /// Translates a TEdit-made frame label (no game equivalent) through the application's UI resources.
    /// Lettered on/off variants ("B On") keep the letter and translate the state.
    /// </summary>
    private static string? ResolveFrameText(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        // A resource that still holds the English text (not yet translated) counts as unresolved, so the
        // name composer keeps its category label instead of treating the English text as a translation.
        if (LocalizationUiLabels.Get(LocalizationUiLabels.FrameTextPrefix + text) is { } label)
            return label == text ? null : label;

        int lastSpace = text.LastIndexOf(' ');
        if (lastSpace > 0 && lastSpace <= 2)
        {
            string state = text[(lastSpace + 1)..];
            if ((state == "On" || state == "Off")
                && LocalizationUiLabels.Get(LocalizationUiLabels.FrameTextPrefix + state) is { } stateLabel
                && stateLabel != state)
                return text[..lastSpace] + " " + stateLabel;
        }

        return null;
    }

    /// <summary>Frames without a real name: blank, the "Default" placeholder, or a bare legacy number.</summary>
    private static bool IsPlaceholderFrameName(string? name) =>
        string.IsNullOrWhiteSpace(name) || name == "Default" || name.All(char.IsDigit);

    /// <summary>Builds the full localized name for a tile frame style (base name, variant and anchor suffix).</summary>
    public string GetLocalizedFrameName(TileProperty tile, FrameProperty frame)
    {
        if (Localization is not { } loc)
        {
            // English also uses display resources so abbreviated directions are expanded.
            bool useTileName = IsPlaceholderFrameName(frame.Name)
                && !string.IsNullOrWhiteSpace(tile.Name) && tile.Name != "Default";
            string englishName = useTileName ? tile.Name : ResolveFrameText(frame.Name) ?? frame.Name;
            if (!string.IsNullOrWhiteSpace(frame.Variety) && (!useTileName || frame.Variety != "None"))
                englishName += ": " + (ResolveFrameText(frame.Variety) ?? frame.Variety);
            return WithAnchor(englishName, frame);
        }

        // 1. Base name from the style lookup, falling back to the tile's own name for default frames.
        string baseName = ResolveStyleName(loc, frame.Name);
        if (baseName == frame.Name
            && IsPlaceholderFrameName(frame.Name)
            && !string.IsNullOrWhiteSpace(tile.LocalizedName) && tile.LocalizedName != "Default")
            baseName = tile.LocalizedName;

        // 2. Resolve the variant/style name (banners, paintings, trophies, direct style lookup and suffix variants).
        string? localizedVariety = null;
        bool varietyResolved = false;
        if (!string.IsNullOrWhiteSpace(frame.Variety) && frame.Variety != "None")
        {
            // Boss trophies: the variant is the full item name ("Moon Lord Trophy") or the boss name
            // ("Eye of Cthulhu" + " Trophy"). The item name is the whole display name; never prefix the category.
            if (frame.Name == "Boss Trophy"
                && (ResolveItemName(loc, frame.Variety) ?? ResolveItemName(loc, frame.Variety + " Trophy")) is { } trophyItem)
                return WithAnchor(trophyItem, frame);

            // Banners / paintings: the variant is the item name (e.g. Blue Slime Banner).
            if (ResolveItemName(loc, frame.Variety) is { } directItem)
            {
                // Painting tiles (keys Painting3X3/4X3/6X4/2X3/3X2) use the variant's item name as the full display
                // name (boss trophies on tile 240 are handled above).
                bool isPaintingTile = tile.Key?.StartsWith("Painting", StringComparison.Ordinal) == true;
                if (frame.Name.EndsWith("Banner", StringComparison.OrdinalIgnoreCase) ||
                    frame.Name == "Painting" || isPaintingTile)
                {
                    return WithAnchor(directItem, frame);
                }
                localizedVariety = directItem;
                varietyResolved = true;
            }
            // TEdit-made descriptors (platform/stair pieces, on/off states) from the UI resources.
            else if (ResolveFrameText(frame.Variety) is { } frameTextVal)
            {
                localizedVariety = frameTextVal;
                varietyResolved = true;
            }
            // Compound suffix pattern (e.g. split "Flat A" into "Flat" + " A").
            // Descriptors with no translation stay English.
            else if (ResolveVarietySuffix(loc, frame.Variety) is { } suffixVal)
            {
                localizedVariety = suffixVal;
                varietyResolved = true;
            }
            else
            {
                localizedVariety = frame.Variety;
            }
        }

        // 3. Compose the full name and append the anchor suffix.
        // An unresolved style name ("Rocket" on tile 216, "Painting" on the painting tiles) is a category
        // label rather than a display name: when its variant is localized, show the variant alone instead of
        // prefixing the untranslated English label.
        string name;
        if (varietyResolved && baseName == frame.Name)
        {
            name = localizedVariety!;
        }
        else
        {
            name = baseName;
            if (!string.IsNullOrWhiteSpace(localizedVariety))
                name += ": " + localizedVariety;
        }
        return WithAnchor(name, frame);
    }

    /// <summary>Appends the localized anchor suffix (e.g. " [Left]") when the frame has an anchor.</summary>
    private string WithAnchor(string name, FrameProperty frame) =>
        frame.Anchor == FrameAnchor.None ? name : $"{name} [{GetLocalizedAnchor(frame.Anchor)}]";

    /// <summary>Resolves a style/variant name to a localized item name (by item key, then directly by name).</summary>
    private string? ResolveItemName(LocalizationData loc, string name)
    {
        if (_itemKeyByName.TryGetValue(name, out var key) && loc.Items.TryGetValue(key, out var value))
            return value;
        if (loc.Items.TryGetValue(name, out var directValue))
            return directValue;
        // TEdit frame names that match an internal Terraria item key with spaces (e.g. "Zombie Eskimo Banner" -> "ZombieEskimoBanner").
        if (name.Contains(' ') && loc.Items.TryGetValue(name.Replace(" ", ""), out var keyValue))
            return keyValue;
        // Text Statue frames omit the single quotes from the game's item names ("0 Statue" -> AlphabetStatue0).
        if (name.Length == 8
            && name.EndsWith(" Statue", StringComparison.Ordinal)
            && char.IsAsciiLetterOrDigit(name[0])
            && loc.Items.TryGetValue("AlphabetStatue" + char.ToUpperInvariant(name[0]), out var statueValue))
            return statueValue;
        // TEdit frame names that differ from the game's item name (kept as-is because they are identities).
        if (FrameItemNameAliases.TryGetValue(name, out var itemName)
            && _itemKeyByName.TryGetValue(itemName, out var aliasKey)
            && loc.Items.TryGetValue(aliasKey, out var aliasValue))
            return aliasValue;
        return null;
    }

    /// <summary>Display-only aliases from TEdit frame names to the game's English item names.</summary>
    private static readonly Dictionary<string, string> FrameItemNameAliases = new(StringComparer.Ordinal)
    {
        ["Spooky Platform"] = "Spooky Wood Platform",
        ["Dynasty Platform"] = "Dynasty Wood Platform",
        ["Pillagin Me Pixels"] = "Pillagin' Me Pixels",
        ["Presents"] = "Present",
        ["Party Presents"] = "Party Present",
        ["Books"] = "Book",
        ["Tombstones"] = "Tombstone",
        ["Catacombs"] = "Catacomb",
        // Frame names that misspell the item they show and have no matching item key.
        ["Hemoglobin Shark Banner"] = "Hemogoblin Shark Banner",
        ["Grolem Banner"] = "Granite Golem Banner",
    };

    /// <summary>Resolves by base name + variant suffix (e.g. split 'Flat A' into 'Flat' + ' A').</summary>
    private string? ResolveVarietySuffix(LocalizationData loc, string variety)
    {
        int lastSpace = variety.LastIndexOf(' ');
        if (lastSpace <= 0)
            return null;

        // Longest base first: "Blue Portal 0 deg Left" composes "Blue Portal" with "0 deg Left".
        for (int space = lastSpace; space > 0; space = variety.LastIndexOf(' ', space - 1))
        {
            var basePart = variety[..space];
            var baseResolved = ResolveItemName(loc, basePart) ?? ResolveFrameText(basePart);
            if (baseResolved is null)
                continue;

            var suffix = variety[(space + 1)..];
            if (ResolveFrameText(suffix) is { } suffixResolved)
                return baseResolved + " " + suffixResolved;
            if (space == lastSpace && IsVariantIdentifierSuffix(suffix))
                return baseResolved + variety[space..]; // keep an untranslated variant identifier (e.g. A, 1, (Echo))
        }
        return null;
    }

    private static bool IsVariantIdentifierSuffix(ReadOnlySpan<char> suffix)
    {
        if (suffix.SequenceEqual("(Echo)"))
            return true;
        if (suffix.Length is < 1 or > 3)
            return false;
        var digits = char.IsAsciiLetterUpper(suffix[0]) ? suffix[1..] : suffix;
        if (digits.Length > 2)
            return false;
        foreach (char c in digits)
            if (!char.IsAsciiDigit(c))
                return false;
        return true;
    }
}
