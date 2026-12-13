using System;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using TEdit.Common;
using TEdit.Terraria.Player;

namespace TEdit5.Services;

// WPF PlayerPreviewRenderer's standing pose. Each source is borrowed only while
// blending its frame, so player edits don't require a GL context or GPU readback.
internal static class PlayerPortrait
{
    private const int Width = 40, Height = 56;

    public static Bitmap? RenderHair(int index)
    {
        if (index < 0) return null;
        using var sheet = AppTextures.Open($"Player_Hair_{index + 1}");
        if (sheet == null) return null;
        var pixels = new byte[Width * Height * 4];
        Composite(pixels, sheet.Pixels, sheet.Width, sheet.Height, new TEditColor(151, 100, 69), 0, 0);
        return Scale(pixels, 2);
    }

    public static Bitmap? RenderPreview(PlayerCharacter player, int scale = 4,
        int? armorHeadSlot = null, int? armorBodySlot = null, int? armorLegsSlot = null,
        TEditColor? dyeHead = null, TEditColor? dyeBody = null, TEditColor? dyeLegs = null,
        bool showHairWithHelmet = true,
        int? wingSlot = null, int? backSlot = null, int? balloonSlot = null,
        int? shoeSlot = null, int? waistSlot = null, int? neckSlot = null,
        int? faceSlot = null, int? shieldSlot = null,
        int? handOnSlot = null, int? handOffSlot = null, int? frontSlot = null)
    {
        if (!AppTextures.IsAvailable) return null;
        if (scale <= 0) throw new ArgumentOutOfRangeException(nameof(scale));
        var a = player.Appearance;
        int variant = a.SkinVariant;
        bool female = variant is >= 4 and <= 7 or 9;
        int torso = female ? 2 * Height : 0;
        var pixels = new byte[Width * Height * 4];
        bool loaded = false;

        bool Blend(string key, TEditColor? tint, int x = 0, int y = 0)
        {
            using var sheet = AppTextures.Open(key);
            if (sheet == null) return false;
            Composite(pixels, sheet.Pixels, sheet.Width, sheet.Height, tint, x, y);
            loaded = true;
            return true;
        }

        void Body(int part, TEditColor? tint, bool composite = false, bool shoulder = false)
        {
            int v = variant;
            while (!Blend($"Player_{v}_{part}", tint, shoulder ? Width : 0, shoulder ? torso + Height : composite ? torso : 0))
            {
                if (v == 0) return;
                v = v switch { 5 or 6 or 7 or 9 => 4, 11 => 10, _ => 0 };
            }
        }

        void Accessory(string name, int? slot, TEditColor? tint = null)
        {
            if (slot.HasValue) Blend($"{name}_{slot.Value}", tint);
        }

        Body(7, a.SkinColor);
        if (armorBodySlot == null)
        {
            Body(8, a.UnderShirtColor);
            Body(13, a.ShirtColor);
        }
        Accessory("Acc_HandsOff", handOffSlot);
        Accessory("Wings", wingSlot);
        Accessory("Acc_Back", backSlot);
        Accessory("Acc_Balloon", balloonSlot);
        Body(10, a.SkinColor);
        if (armorLegsSlot == null)
        {
            Body(12, a.ShoeColor);
            Body(11, a.PantsColor);
        }
        if (armorBodySlot == null) Body(14, a.ShirtColor);
        Accessory("Armor_Legs", armorLegsSlot, dyeLegs);
        Accessory("Acc_Shoes", shoeSlot);
        Body(3, a.SkinColor, true);
        if (armorBodySlot is { } armor)
        {
            if (!female || !Blend($"Armor/Armor_Female_{armor}", dyeBody))
                Blend($"Armor/Armor_{armor}", dyeBody);
        }
        else
        {
            Body(4, a.UnderShirtColor, shoulder: true);
            Body(6, a.ShirtColor, shoulder: true);
            Body(4, a.UnderShirtColor, true);
            Body(6, a.ShirtColor, true);
            Body(5, a.SkinColor, true);
        }
        Accessory("Acc_Waist", waistSlot);
        Accessory("Acc_Neck", neckSlot);
        Body(0, a.SkinColor);
        Body(1, null);
        Body(2, a.EyeColor);
        Body(15, a.SkinColor);
        if (armorHeadSlot == null || showHairWithHelmet) Blend($"Player_Hair_{a.Hair + 1}", a.HairColor);
        Accessory("Acc_Face", faceSlot);
        Accessory("Armor_Head", armorHeadSlot, dyeHead);
        Accessory("Acc_Shield", shieldSlot);
        Body(9, a.SkinColor);
        Accessory("Acc_HandsOn", handOnSlot);
        Accessory("Acc_Front", frontSlot);
        return loaded ? Scale(pixels, scale) : null;
    }

    private static unsafe Bitmap Scale(byte[] pixels, int scale)
    {
        var scaled = new byte[checked(pixels.Length * scale * scale)];
        int width = Width * scale;
        for (int y = 0; y < Height * scale; y++)
        for (int x = 0; x < width; x++)
            pixels.AsSpan(4 * (y / scale * Width + x / scale), 4).CopyTo(scaled.AsSpan(4 * (y * width + x)));
        fixed (byte* data = scaled)
            return new Bitmap(PixelFormat.Rgba8888, AlphaFormat.Premul, (IntPtr)data,
                new PixelSize(width, Height * scale), new Vector(96, 96), width * 4);
    }

    private static void Composite(byte[] dst, byte[] src, int width, int height, TEditColor? tint, int x, int y)
    {
        int w = Math.Min(Width, width - x), h = Math.Min(Height, height - y);
        for (int row = 0; row < h; row++)
        for (int col = 0; col < w; col++)
        {
            int i = 4 * ((y + row) * width + x + col), j = 4 * (row * Width + col);
            int inverse = 255 - src[i + 3];
            if (inverse == 255) continue;
            dst[j] = (byte)((src[i] * (tint?.R ?? 255) + dst[j] * inverse) / 255);
            dst[j + 1] = (byte)((src[i + 1] * (tint?.G ?? 255) + dst[j + 1] * inverse) / 255);
            dst[j + 2] = (byte)((src[i + 2] * (tint?.B ?? 255) + dst[j + 2] * inverse) / 255);
            dst[j + 3] = (byte)(src[i + 3] + dst[j + 3] * inverse / 255);
        }
    }
}
