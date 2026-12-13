using System.Collections.Generic;
using TEdit.Common;
using TEdit.Terraria;
using TEdit.Terraria.Objects;

namespace TEdit5.ViewModels.Player;

internal readonly record struct PlayerOutfit(int? Head, int? Body, int? Legs, TEditColor? HeadDye,
    TEditColor? BodyDye, TEditColor? LegsDye, bool ShowHair)
{
    public static PlayerOutfit Resolve(PlayerEditorViewModel editor)
    {
        if (!editor.ShowArmorPreview) return new(null, null, null, null, null, null, true);

        // WPF pairs each functional slot with the vanity slot three rows below it.
        // The functional slot's visibility and dye apply to both.
        var slots = editor.Equipment.Slots;
        ItemProperty? Armor(int index)
        {
            if (!slots[index].Visible) return null;
            var vanity = slots[index + 3].Item.NetId;
            return WorldConfiguration.ItemLookupTable.GetValueOrDefault(
                vanity > 0 ? vanity : slots[index].Item.NetId);
        }
        TEditColor? Dye(int index) => slots[index].Dye is { NetId: > 0 } item
            ? WorldConfiguration.DyeColorById.GetValueOrDefault(item.NetId)?.Color : null;

        var head = Armor(0);
        return new(head?.Head, Armor(1)?.Body, Armor(2)?.Legs, Dye(0), Dye(1), Dye(2),
            head == null || head.DrawFullHair == true || head.DrawHatHair == true);
    }
}
