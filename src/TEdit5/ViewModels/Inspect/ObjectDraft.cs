using System;
using System.Collections.Generic;
using System.Linq;
using TEdit.Configuration;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit.Terraria.Objects;

namespace TEdit5.ViewModels.Inspect;

public record TreeAnchor(int X, int Y);

internal record ObjectTarget(object Source, string Name, int X, int Y)
{
    public override string ToString() => $"{Name} ({X}, {Y})";

    public static ObjectTarget From(object source) => source switch
    {
        Sign sign => new(sign, Language.specialtile_label_signtext, sign.X, sign.Y),
        Chest chest => new(chest, string.IsNullOrEmpty(chest.Name) ? Language.find_result_type_chest :
            $"{Language.find_result_type_chest} · {chest.Name}", chest.X, chest.Y),
        TileEntity entity => new(entity, $"#{entity.Id} · {WorldConfiguration.GetTileProperties((int)entity.TileType)?.LocalizedName ?? Language.sidebar_tileentity_title}", entity.PosX, entity.PosY),
        TreeAnchor tree => new(tree, Language.specialtile_label_xmas_deco, tree.X, tree.Y),
        _ => throw new ArgumentOutOfRangeException(nameof(source))
    };
}

internal sealed class SlotDraft(string label, Item item, Action<Item> commit,
    IReadOnlyDictionary<int, ItemProperty>? choices = null) : ReactiveObject
{
    public IReadOnlyDictionary<int, ItemProperty>? Choices { get; } = choices;
    internal IEnumerable<ItemProperty> VisibleChoices(bool showAll) =>
        Choices != null && !showAll
            ? Choices.Where(entry => ContentVersionFilter.IsItemAllowed(entry.Key)).Select(entry => entry.Value)
            : WorldConfiguration.ItemProperties.Where(item => ContentVersionFilter.IsItemAllowed(item.Id));
    public Item Item { get; private set; } = item;
    public string Label => $"{label} · {(Item.StackSize == 0 ? Language.common_none : Item.Name)} × {Item.StackSize}";
    public bool Edited { get; private set; }

    public void Replace(Item? item)
    {
        Item = item?.Copy() ?? new();
        Edited = true;
        this.RaisePropertyChanged(nameof(Label));
    }

    public void Maximize()
    {
        if (!Item.IsModItem && WorldConfiguration.ItemLookupTable.GetValueOrDefault(Item.NetId) is { MaxStackSize: > 0 } type)
            Change(i => i.StackSize = type.MaxStackSize);
    }

    public void Change(Action<Item> update)
    {
        update(Item);
        Edited = true;
        this.RaisePropertyChanged(nameof(Label));
    }

    public void Save()
    {
        if (Edited) commit(Item.Copy());
    }
}

/// <summary>Cancel discards the draft. Keep untouched slots intact, including opaque mod data.</summary>
internal sealed class ObjectDraft
{
    private readonly string _originalText;
    private readonly int _originalTreeData;
    private bool _entityEdited;
    public bool HasChanges => Text != _originalText || TreeData != _originalTreeData ||
        _entityEdited || Slots.Any(slot => slot.Edited);

    public ObjectTarget Target { get; }
    public string Text { get; set; } = "";
    public TileEntity? Entity { get; }
    public int TreeData { get; set; }
    public List<SlotDraft> Slots { get; } = [];

    public ObjectDraft(World world, ObjectTarget target, bool showAllRackItems = false)
    {
        Target = target;
        switch (target.Source)
        {
            case Sign sign:
                Text = sign.Text;
                break;
            case Chest chest:
                Text = chest.Name;
                for (var i = 0; i < Math.Min(chest.MaxItems, chest.Items.Count); i++)
                {
                    int index = i;
                    Slots.Add(new($"#{i + 1}", chest.Items[i]?.Copy() ?? new(), value => chest.Items[index] = value));
                }
                break;
            case TileEntity entity:
                Entity = entity.Copy();
                // TileEntity.Copy intentionally omits the instance ID for paste.
                Entity.Id = entity.Id;
                Entity.PropertyChanged += (_, _) => _entityEdited = true;
                if (entity.EntityType is TileEntityType.ItemFrame or TileEntityType.WeaponRack or
                    TileEntityType.FoodPlatter or TileEntityType.DeadCellsDisplayJar)
                    Slots.Add(new(Language.tileentity_items, entity.ToItem(), entity.FromItem, entity.EntityType switch
                    {
                        TileEntityType.WeaponRack when !showAllRackItems && (entity.NetId == 0 ||
                            WorldConfiguration.RackableItems.ContainsKey(entity.NetId)) => WorldConfiguration.RackableItems,
                        TileEntityType.FoodPlatter => WorldConfiguration.FoodItems,
                        _ => null
                    }));
                AddSlots(entity.Items, false);
                AddSlots(entity.Dyes, true);
                for (int i = 0; i < entity.Misc.Count; i++)
                {
                    int index = i;
                    Slots.Add(new(Language.specialtile_label_weapon, entity.Misc[i]?.ToItem() ?? new(),
                        value => entity.Misc[index] = value, WorldConfiguration.RackableItems));
                }
                break;
            case TreeAnchor tree:
                TreeData = world.Tiles[tree.X, tree.Y].V;
                break;
        }
        _originalText = Text;
        _originalTreeData = TreeData;
    }

    private void AddSlots(IList<TileEntityItem> slots, bool dye)
    {
        for (int i = 0; i < slots.Count; i++)
        {
            int index = i;
            var (label, choices) = EquipmentSlot(i, dye);
            Slots.Add(new(dye ? $"{label} · {Language.player_equip_label_dye}" : label,
                slots[i]?.ToItem() ?? new(), value => slots[index] = value, dye ? WorldConfiguration.DyeItems : choices));
        }
    }

    private (string Label, IReadOnlyDictionary<int, ItemProperty>? Choices) EquipmentSlot(int index, bool dye)
    {
        if (Entity?.EntityType == TileEntityType.HatRack)
            return ($"{Language.specialtile_label_head} {index + 1}", WorldConfiguration.ArmorHeadItems);
        return index switch
        {
            0 => (Language.specialtile_label_head, WorldConfiguration.ArmorHeadItems),
            1 => (Language.specialtile_label_body, WorldConfiguration.ArmorBodyItems),
            2 => (Language.specialtile_label_legs, WorldConfiguration.ArmorLegsItems),
            3 => (Language.specialtile_label_acc1, WorldConfiguration.AccessoryItems),
            4 => (Language.specialtile_label_acc2, WorldConfiguration.AccessoryItems),
            5 => (Language.specialtile_label_acc3, WorldConfiguration.AccessoryItems),
            6 => (Language.specialtile_label_acc4, WorldConfiguration.AccessoryItems),
            7 => (Language.specialtile_label_acc5, WorldConfiguration.AccessoryItems),
            8 => (dye ? Language.specialtile_label_weapon : Language.specialtile_label_mount, WorldConfiguration.MountItems),
            _ => ($"{Language.tileentity_items} {index + 1}", null)
        };
    }

    private bool CanCommit(World world, TileEntity source, TileEntity draft)
    {
        if (source.EntityType != draft.EntityType || source.PosX != Target.X || source.PosY != Target.Y ||
            source.Items.Count != draft.Items.Count || source.Dyes.Count != draft.Dyes.Count ||
            source.Misc.Count != draft.Misc.Count) return false;
        if (draft.Id != source.Id && (draft.Id < 0 || world.TileEntities.Any(e => e.Id == draft.Id))) return false;
        if (source.PosX == draft.PosX && source.PosY == draft.PosY) return true;
        // Reassigning an entity must not orphan it or displace another entity.
        int x = draft.PosX, y = draft.PosY;
        return world.ValidTileLocation(x, y) && world.Tiles[x, y].IsActive &&
               world.Tiles[x, y].Type == (int)draft.TileType && world.GetAnchor(x, y) == new TEdit.Geometry.Vector2Int32(x, y) &&
               !world.TileEntities.Any(e => e.PosX == x && e.PosY == y);
    }

    public bool Save(World world)
    {
        switch (Target.Source)
        {
            case Sign sign when world.Signs.Contains(sign):
                sign.Text = Text;
                break;
            case Chest chest when world.Chests.Contains(chest) && chest.Items.Count >= Slots.Count:
                chest.Name = Text;
                break;
            case TileEntity entity when world.TileEntities.Contains(entity) && Entity != null:
                if (!CanCommit(world, entity, Entity)) return false;
                entity.Id = Entity.Id;
                entity.PosX = Entity.PosX;
                entity.PosY = Entity.PosY;
                entity.Pose = Entity.Pose;
                entity.LogicCheck = Entity.LogicCheck;
                entity.On = Entity.On;
                entity.Npc = Entity.Npc;
                if (entity.EntityType is TileEntityType.CritterAnchor or TileEntityType.KiteAnchor)
                    entity.NetId = Entity.NetId;
                break;
            case TreeAnchor tree when world.ValidTileLocation(tree.X, tree.Y) &&
                world.Tiles[tree.X, tree.Y] is { IsActive: true, Type: (int)TileType.ChristmasTree }:
                world.Tiles[tree.X, tree.Y].V = (short)TreeData;
                break;
            default:
                return false;
        }
        foreach (var slot in Slots) slot.Save();
        return true;
    }
}
