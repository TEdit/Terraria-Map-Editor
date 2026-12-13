using System;
using System.Collections.Generic;
using System.Linq;
using TEdit.Terraria;
using TEdit.Terraria.DataModel;

namespace TEdit5.ViewModels.WorldPanels;

public partial class BestiaryEntry(BestiaryNpcData npc) : ReactiveObject
{
    public BestiaryNpcData Npc { get; } = npc;
    [Reactive] private int _kills;
    [Reactive] private bool _near;
    [Reactive] private bool _talked;
}

public sealed class BestiaryViewModel : ReactiveObject
{
    private readonly World _world;
    private readonly Action _modified;
    private string _filter = "";

    public bool CanSave => _world.Version >= 210;
    public IReadOnlyList<BestiaryEntry> Entries { get; }
    public string Filter
    {
        get => _filter;
        set
        {
            this.RaiseAndSetIfChanged(ref _filter, value ?? "");
            this.RaisePropertyChanged(nameof(Results));
        }
    }

    private readonly NpcSort _sort = new();

    public void Sort(NpcColumn column)
    {
        _sort.Toggle(column);
        this.RaisePropertyChanged(nameof(Results));
    }

    public IEnumerable<BestiaryEntry> Results => _sort.Apply(Filtered, e => e.Npc.Id, e => e.Npc.BestiaryDisplayIndex,
        e => e.Npc.LocalizedName, e => e.Npc.BestiaryStars);

    private IEnumerable<BestiaryEntry> Filtered => Entries.Where(e =>
        e.Npc.Name.Contains(Filter, StringComparison.OrdinalIgnoreCase) ||
        e.Npc.LocalizedName.Contains(Filter, StringComparison.OrdinalIgnoreCase) ||
        e.Npc.BestiaryId.Contains(Filter, StringComparison.OrdinalIgnoreCase) ||
        e.Npc.Id.ToString().Contains(Filter) ||
        e.Npc.BestiaryDisplayIndex.ToString().Contains(Filter));

    public BestiaryViewModel(World world, Action modified)
    {
        _world = world;
        _modified = modified;
        Entries = WorldConfiguration.BestiaryData.NpcData.Values
            .Where(npc => npc.CanTalk || npc.IsCritter || npc.IsKillCredit)
            .OrderBy(npc => npc.BestiaryId)
            .Select(npc => new BestiaryEntry(npc)).ToArray();
        Load();
    }

    public void Load()
    {
        foreach (var entry in Entries)
        {
            var id = entry.Npc.BestiaryId;
            entry.Kills = _world.Bestiary.NPCKills.GetValueOrDefault(id);
            entry.Near = _world.Bestiary.NPCNear.Contains(id);
            entry.Talked = _world.Bestiary.NPCChat.Contains(id);
        }
    }

    public void Complete()
    {
        if (!CanSave) return;
        foreach (var entry in Entries)
        {
            if (entry.Npc.IsKillCredit) entry.Kills = Math.Max(entry.Kills, 150);
            if (entry.Npc.IsCritter) entry.Near = true;
            if (entry.Npc.CanTalk) entry.Talked = true;
        }
        Save();
    }

    public void Reset()
    {
        if (!CanSave) return;
        foreach (var entry in Entries)
        {
            entry.Kills = 0;
            entry.Near = entry.Talked = false;
        }
        Save();
        UpdateKillTally();
    }

    public void Save()
    {
        if (!CanSave) return;
        // Patch recognized fields only. Mod entries may not exist in the current catalog.
        var bestiary = _world.Bestiary;
        foreach (var entry in Entries)
        {
            var npc = entry.Npc;
            var id = npc.BestiaryId;
            if (npc.IsKillCredit)
            {
                if (entry.Kills > 0) bestiary.NPCKills[id] = entry.Kills;
                else bestiary.NPCKills.Remove(id);
            }
            if (npc.IsCritter)
            {
                if (entry.Near) bestiary.NPCNear.Add(id);
                else bestiary.NPCNear.Remove(id);
            }
            if (npc.CanTalk)
            {
                if (entry.Talked) bestiary.NPCChat.Add(id);
                else bestiary.NPCChat.Remove(id);
            }
        }
        _modified();
    }

    public void UpdateKillTally()
    {
        if (!CanSave) return;
        var tally = _world.KilledMobs;
        foreach (var group in Entries.Where(e => e.Npc.IsKillCredit).GroupBy(e => e.Npc.BannerId))
        {
            if (group.Key < 0 || group.Key >= tally.Count) continue;
            tally[group.Key] = (int)Math.Min(int.MaxValue, group.Sum(e => (long)Math.Max(e.Kills, 0)));
        }
        _modified();
    }
}
