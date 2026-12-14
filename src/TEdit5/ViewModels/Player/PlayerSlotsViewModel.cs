using System;
using System.Collections.Generic;
using System.Linq;
using TEdit.Configuration;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit.Terraria.Player;

namespace TEdit5.ViewModels.Player;

public sealed class PlayerSlotsViewModel : ReactiveObject
{
    private int _selectedIndex;
    public PlayerEditorViewModel Editor { get; }
    public IReadOnlyList<PlayerSlot> Slots { get; }
    public bool Stackable { get; }
    public string EditLabel => Stackable ? Language.specialtile_label_editselecteditem : Language.player_equip_label_edit_item;
    public PlayerSlot Selected => Slots[SelectedIndex];
    public IReadOnlyList<ItemChoice> Choices => Visible(Stackable ? Editor.Items : SelectedIndex switch
    {
        0 or 3 => Editor.Heads,
        1 or 4 => Editor.Bodies,
        2 or 5 => Editor.Legs,
        < PlayerConstants.MaxArmorSlots => Editor.Accessories,
        _ => Editor.Items
    });
    public IReadOnlyList<ItemChoice> DyeChoices => Visible(Editor.Dyes);

    private static IReadOnlyList<ItemChoice> Visible(IReadOnlyList<ItemChoice> items) =>
        ContentVersionFilter.IsActive ? items.Where(item => ContentVersionFilter.IsItemAllowed(item.Id)).ToArray() : items;

    internal void RefreshContentVersion()
    {
        this.RaisePropertyChanged(nameof(Choices));
        this.RaisePropertyChanged(nameof(DyeChoices));
    }
    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            if (value == _selectedIndex || value < 0 || value >= Slots.Count) return;
            this.RaiseAndSetIfChanged(ref _selectedIndex, value);
            this.RaisePropertyChanged(nameof(Selected));
            this.RaisePropertyChanged(nameof(Choices));
        }
    }

    private PlayerSlotsViewModel(PlayerEditorViewModel editor, IReadOnlyList<PlayerSlot> slots, bool stackable)
    {
        Editor = editor;
        Slots = slots;
        Stackable = stackable;
    }

    public static PlayerSlotsViewModel Storage(PlayerEditorViewModel editor, IEnumerable<PlayerItem> items, bool favorite)
        => new(editor, items.Select((item, index) => new PlayerSlot((index + 1).ToString(), item, favorite)).ToArray(), true);

    public static PlayerSlotsViewModel Equipment(PlayerEditorViewModel editor, int index)
    {
        // Browsing loadouts must never change which loadout is equipped on disk.
        var player = editor.Player;
        var current = player.CurrentLoadoutIndex == index;
        var armor = current ? player.Armor : player.Loadouts[index].Armor;
        var dye = current ? player.Dye : player.Loadouts[index].Dye;
        var hide = current ? player.HideVisibleAccessory : player.Loadouts[index].Hide;
        var favorite = player.Version >= 322;
        var slots = new List<PlayerSlot>();
        static string Label(string name) => Language.ResourceManager.GetString("player_slot_" + name, Language.Culture)!;
        string[] armorLabels = [Language.specialtile_label_head, Language.specialtile_label_body, Language.specialtile_label_legs];
        string[] miscLabels = [Label("pet"), Label("light_pet"), Label("minecart"), Language.specialtile_label_mount, Label("hook")];
        for (int i = 0; i < armor.Count; i++)
        {
            // The vanity rows share the functional slots' dye and have no visibility flag.
            int flag = i < 6 ? i % 3 : (i - 6) % 7 + 3;
            bool vanity = i is >= 3 and <= 5 or >= 13;
            var label = flag < 3 ? armorLabels[flag] : string.Format(Label("accessory"), flag - 2);
            var slot = new PlayerSlot(vanity ? string.Format(Label("vanity"), label) : label, armor[i], favorite,
                dye[flag], i == 0 ? Language.player_equip_label_equipment : null);
            if (!vanity)
                slot.SetVisibility(!hide[flag], visible =>
                {
                    hide[flag] = !visible;
                    if (flag < 3) editor.RefreshPortrait();
                    editor.IsModified = true;
                });
            slots.Add(slot);
        }

        for (int i = 0; i < player.MiscEquips.Count; i++)
        {
            int mask = 1 << i;
            var slot = new PlayerSlot(miscLabels[i], player.MiscEquips[i], false, player.MiscDyes[i],
                i == 0 ? Language.player_equip_label_misc : null);
            slot.SetVisibility((player.HideMisc & mask) == 0, visible =>
            {
                player.HideMisc = (byte)(visible ? player.HideMisc & ~mask : player.HideMisc | mask);
                editor.IsModified = true;
            });
            slots.Add(slot);
        }
        return new PlayerSlotsViewModel(editor, slots, false);
    }

    public void Copy(PlayerSlot? slot = null)
    {
        slot ??= Selected;
        if (slot.Dye is { } dye)
            Editor.EquipmentClipboard = (slot.Item.Copy(), dye.Copy());
        else
            Editor.Clipboard = slot.Item.Copy();
    }

    public void Paste(PlayerSlot? slot = null)
    {
        slot ??= Selected;
        if (slot.Dye is { } dye)
        {
            if (Editor.EquipmentClipboard is not { } equipment) return;
            PasteItem(slot.Item, equipment.Item);
            PasteItem(dye, equipment.Dye);
        }
        else if (Editor.Clipboard is { } source)
            PasteItem(slot.Item, source);

        // Like the WPF editor, paste keeps the destination's favorite flag.
        static void PasteItem(PlayerItem target, PlayerItem source)
        {
            target.NetId = source.NetId;
            target.Prefix = source.Prefix;
            target.StackSize = source.StackSize;
        }
    }

    public void Clear(PlayerSlot? slot = null)
    {
        slot ??= Selected;
        var empty = new PlayerItem();
        AssignTo(slot.Item, empty, false);
        if (slot.Dye is { } dye) AssignTo(dye, empty, false);
    }

    public void Assign(PlayerItem source) => AssignTo(Selected.Item, source, Selected.CanFavorite);
    public void AssignDye(PlayerItem source)
    {
        if (Selected.Dye is { } dye) AssignTo(dye, source, Selected.CanFavorite);
    }

    private void AssignTo(PlayerItem target, PlayerItem source, bool favorite)
    {
        target.NetId = source.NetId;
        target.StackSize = Stackable ? source.StackSize : source.NetId == 0 ? 0 : 1;
        target.Prefix = source.Prefix;
        target.Favorited = favorite && source.Favorited;
    }

    public void MaxStack(PlayerSlot? slot = null)
    {
        var item = (slot ?? Selected).Item;
        if (Stackable && item.NetId > 0 && WorldConfiguration.ItemLookupTable.TryGetValue(item.NetId, out var info))
            item.StackSize = Math.Max(1, info.MaxStackSize);
    }
}

public sealed class PlayerSlot(string label, PlayerItem item, bool canFavorite, PlayerItem? dye = null, string? heading = null) : ReactiveObject
{
    private bool _visible;
    private Action<bool>? _setVisible;
    public string Label { get; } = label;
    public PlayerItem? Dye { get; } = dye;
    public string? Heading { get; } = heading;
    public bool IsStorage => Dye == null;
    public PlayerItem Item { get; } = item;
    public bool CanFavorite { get; } = canFavorite;
    public bool CanToggleVisibility => _setVisible != null;
    public bool Visible
    {
        get => _visible;
        set
        {
            if (_visible == value || _setVisible == null) return;
            this.RaiseAndSetIfChanged(ref _visible, value);
            _setVisible(value);
        }
    }

    internal void SetVisibility(bool visible, Action<bool> setVisible)
    {
        _visible = visible;
        _setVisible = setVisible;
    }
}
