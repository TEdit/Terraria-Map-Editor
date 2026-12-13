using System;
using System.Collections.Generic;
using System.Linq;
using TEdit.Terraria;
using TEdit.ViewModel;

namespace TEdit5.ViewModels.WorldPanels;

public sealed record NpcVariant(int SpriteId, int Index, string Name);

public sealed class NpcRow(int id, string name, string localizedName, List<string>? variants, bool shimmer,
    int instance, Action modified, bool canFocus)
    : NpcListItem(id, name, localizedName, variants!, shimmer, instance)
{
    public bool CanFocus => canFocus;
    public bool ShowVariants => IsOnMap && HasVariants;
    public IEnumerable<NpcVariant> Variants => AvailableVariants?.Select((name, i) =>
        new NpcVariant(SpriteId, i, name)) ?? [];
    public int SelectedVariant
    {
        get => VariantIndex;
        set
        {
            if (!ShowVariants || value < 0 || value >= AvailableVariants.Count || value == VariantIndex) return;
            VariantIndex = value;
            this.RaisePropertyChanged();
        }
    }

    public string? DisplayName
    {
        get => WorldNpc?.DisplayName;
        set
        {
            if (WorldNpc == null || value == null || WorldNpc.DisplayName == value) return;
            WorldNpc.DisplayName = value;
            modified();
            this.RaisePropertyChanged();
        }
    }
}

public sealed class NpcPanelViewModel(World world, Action modified, Action<int, int>? focus,
    Func<bool>? canFocus = null, ToolSelectionViewModel? tools = null) : ReactiveObject
{
    private string _search = "";
    public bool CanFocus => focus != null && (canFocus?.Invoke() ?? true);
    public bool CanSelect => tools?.Tools.Any(t => t.Name == "Point") == true;

    public void Select(string name)
    {
        if (tools?.Points.FirstOrDefault(p => p.Name == name) is { } target && tools.SelectTool("Point"))
            tools.SelectedPoint = target;
    }

    public string Search
    {
        get => _search;
        set
        {
            this.RaiseAndSetIfChanged(ref _search, value ?? "");
            this.RaisePropertyChanged(nameof(Results));
        }
    }

    public IEnumerable<NpcRow> Results => Catalog()
        .Where(n => n.LocalizedName.Contains(Search, StringComparison.OrdinalIgnoreCase)
            || n.Name.Contains(Search, StringComparison.OrdinalIgnoreCase)
            || n.WorldNpc?.DisplayName?.Contains(Search, StringComparison.OrdinalIgnoreCase) == true)
        .OrderByDescending(n => n.IsOnMap).ThenBy(n => n.LocalizedName);

    private IEnumerable<NpcRow> Catalog()
    {
        var byType = world.NPCs.ToLookup(n => n.SpriteId);
        foreach (var (id, name) in WorldConfiguration.NpcNames)
        {
            WorldConfiguration.NpcById.TryGetValue(id, out var data);
            int instance = 0;
            foreach (var npc in byType[id].DefaultIfEmpty())
            {
                var row = new NpcRow(id, name, data?.LocalizedName ?? name, data?.Variants,
                    data?.CanShimmer ?? false, instance == 0 ? -1 : instance, modified, CanFocus)
                {
                    World = world,
                    WorldNpc = npc!
                };
                row.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName is nameof(row.VariantIndex) or nameof(row.IsPartying) or nameof(row.IsShimmered))
                        modified();
                };
                yield return row;
                instance++;
            }
        }
    }

    public void Add(NpcListItem item)
    {
        if (!WorldConfiguration.NpcNames.TryGetValue(item.SpriteId, out var name) ||
            world.NPCs.Any(n => n.SpriteId == item.SpriteId)) return;
        world.NPCs.Add(new NPC
        {
            Name = name,
            DisplayName = name,
            Home = new Vector2Int32Observable(world.SpawnX, world.SpawnY),
            Position = new Vector2FloatObservable(world.SpawnX * 16, world.SpawnY * 16),
            IsHomeless = true,
            SpriteId = item.SpriteId
        });
        modified();
        this.RaisePropertyChanged(nameof(Results));
        Select(name);
    }

    public void Remove(NpcListItem item)
    {
        if (item.WorldNpc == null || !world.NPCs.Remove(item.WorldNpc)) return;
        modified();
        this.RaisePropertyChanged(nameof(Results));
    }

    public void Focus(NpcListItem item)
    {
        if (CanFocus && item.WorldNpc?.Position is { } position)
            focus?.Invoke((int)(position.X / 16), (int)(position.Y / 16));
    }
}
