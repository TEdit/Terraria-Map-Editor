using System;
using System.Collections.Generic;
using System.Linq;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit.Terraria.Objects;

namespace TEdit5.ViewModels.WorldPanels;

public sealed class BannersViewModel : ReactiveObject
{
    private readonly World _world;
    private readonly Action _modified;
    private string _filter = "";
    private string _category = Language.common_all;
    public bool CanSave => _world.Version >= 289;
    public IReadOnlyList<BannerItem> Entries { get; }
    public IReadOnlyList<string> Categories { get; }

    public string Filter
    {
        get => _filter;
        set
        {
            this.RaiseAndSetIfChanged(ref _filter, value ?? "");
            this.RaisePropertyChanged(nameof(Results));
        }
    }

    public string Category
    {
        get => _category;
        set
        {
            this.RaiseAndSetIfChanged(ref _category, value ?? Language.common_all);
            this.RaisePropertyChanged(nameof(Results));
        }
    }

    private readonly NpcSort _sort = new();

    public void Sort(NpcColumn column)
    {
        _sort.Toggle(column);
        this.RaisePropertyChanged(nameof(Results));
    }

    public IEnumerable<BannerRow> Results => _sort.Apply(Filtered, b => b.NpcId, b => b.BestiaryIndex, b => b.LocalizedName)
        .GroupBy(b => b.LocalizedCategory)
        .SelectMany(group => group.Select((item, index) => new BannerRow(item, index == 0)));

    private IEnumerable<BannerItem> Filtered => Entries.Where(b =>
        (Category == Language.common_all || Category == b.LocalizedCategory) &&
        (b.LocalizedName.Contains(Filter, StringComparison.OrdinalIgnoreCase) ||
         b.Name.Contains(Filter, StringComparison.OrdinalIgnoreCase) ||
         b.Category.Contains(Filter, StringComparison.OrdinalIgnoreCase) ||
         b.LocalizedCategory.Contains(Filter, StringComparison.OrdinalIgnoreCase) ||
         b.NpcId.ToString().Contains(Filter) || b.BestiaryIndex.ToString().Contains(Filter)));

    public BannersViewModel(World world, Action modified)
    {
        _world = world;
        _modified = modified;
        var npcs = WorldConfiguration.BestiaryData.NpcById.Values.ToLookup(n => n.BannerId);
        Entries = WorldConfiguration.TallyNames.OrderBy(k => k.Key).Select(pair =>
        {
            var (index, name) = pair;
            var npc = npcs[index].FirstOrDefault();
            var category = string.IsNullOrEmpty(npc?.Category) ? "Other" : npc.Category;
            return new BannerItem
            {
                TallyIndex = index,
                Name = name,
                LocalizedName = WorldConfiguration.TallyLocalizedNames.TryGetValue(index, out var localized) ? localized : name,
                Category = category,
                LocalizedCategory = TEdit.UiLabelResolver.ResolveBestiaryCategory(category) ?? category,
                NpcId = npc?.Id ?? 0,
                BestiaryIndex = npc?.BestiaryDisplayIndex ?? 0,
            };
        }).ToArray();
        Categories = [Language.common_all, .. Entries.Select(b => b.LocalizedCategory).Distinct().Order()];
        Load();
    }

    public void RefreshKills()
    {
        foreach (var item in Entries) item.Kills = _world.KilledMobs.ElementAtOrDefault(item.TallyIndex);
    }

    private void Load()
    {
        RefreshKills();
        foreach (var item in Entries) item.Count = _world.ClaimableBanners.ElementAtOrDefault(item.TallyIndex);
    }

    public void SetAll(ushort count)
    {
        foreach (var entry in Entries) entry.Count = count;
    }

    public void Import(string path)
    {
        if (!CanSave) return;
        World.ImportBanners(_world, path);
        Load();
        _modified();
    }

    public void Save()
    {
        if (!CanSave) return;
        foreach (var entry in Entries)
        {
            if (entry.TallyIndex < 0 || entry.TallyIndex >= _world.ClaimableBanners.Count) continue;
            _world.ClaimableBanners[entry.TallyIndex] = entry.Count;
        }
        _modified();
    }
}

public sealed record BannerRow(BannerItem Item, bool ShowCategory)
{
    // The WPF converter selects tile 91's style by tally index. Avalonia reads
    // the same frame catalog directly, without the WPF renderer's sprite cache.
    private const int BannerTile = 91;
    private readonly FrameProperty? _frame = WorldConfiguration.TileProperties
        .ElementAtOrDefault(BannerTile)?.Frames?.ElementAtOrDefault(Item.TallyIndex);
    public int TileId => _frame == null ? -1 : BannerTile;
    public int U => _frame?.UV.X ?? 0;
    public int V => _frame?.UV.Y ?? 0;
}
