using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using TEdit.Terraria.Player;

namespace TEdit.TexturePacks;

// Only paths reachable from vanilla configuration or the renderer are eligible.
internal static class VanillaTextures
{
    public static IEnumerable<string> Names(Func<string, Stream> open)
    {
        JsonElement Read(string name)
        {
            using var stream = open(name);
            return JsonSerializer.Deserialize<JsonElement>(stream);
        }

        foreach (var tile in Read("tiles").EnumerateArray())
            yield return $"Tiles_{tile.GetProperty("id").GetInt32()}";
        foreach (var wall in Read("walls").EnumerateArray())
            if (wall.GetProperty("id").GetInt32() is > 0 and var id) yield return $"Wall_{id}";

        // Item frames store raw IDs, including gaps in items.json. Legacy mannequins
        // encode an armor slot in the hundreds of a signed 16-bit frame coordinate.
        int maxItem = Read("versions").GetProperty("saveVersions").EnumerateArray()
            .Max(v => v.GetProperty("maxItemId").GetInt32());
        for (int id = 1; id <= maxItem; id++) yield return $"Item_{id}";
        for (int slot = 1; slot <= short.MaxValue / 100; slot++)
        {
            yield return $"Armor_Head_{slot}";
            yield return $"Armor_Legs_{slot}";
            yield return $"Armor/Armor_{slot}";
            yield return $"Armor/Armor_Female_{slot}";
        }

        var slots = new (string Property, string Prefix)[]
        {
            ("head", "Armor_Head"), ("legs", "Armor_Legs"), ("body", "Armor/Armor"),
            ("body", "Armor/Armor_Female"), ("wingSlot", "Wings"), ("backSlot", "Acc_Back"),
            ("balloonSlot", "Acc_Balloon"), ("shoeSlot", "Acc_Shoes"), ("waistSlot", "Acc_Waist"),
            ("neckSlot", "Acc_Neck"), ("faceSlot", "Acc_Face"), ("shieldSlot", "Acc_Shield"),
            ("handOnSlot", "Acc_HandsOn"), ("handOffSlot", "Acc_HandsOff"), ("frontSlot", "Acc_Front")
        };
        foreach (var item in Read("items").EnumerateArray())
        {
            if (item.TryGetProperty("textureId", out var alias)) yield return $"Item_{alias.GetInt32()}";
            foreach (var (property, prefix) in slots)
                if (item.TryGetProperty(property, out var slot)) yield return $"{prefix}_{slot.GetInt32()}";
        }
        for (int skin = 0; skin <= 11; skin++)
        for (int part = 0; part <= 15; part++)
            yield return $"Player_{skin}_{part}";
        for (int hair = 1; hair <= PlayerConstants.MaxHairStyles; hair++) yield return $"Player_Hair_{hair}";

        var npcs = Read("npcs").EnumerateArray().ToDictionary(n => n.GetProperty("id").GetInt32());
        foreach (var id in npcs.Keys) yield return $"NPC_{id}";
        foreach (var npc in Read("bestiaryNpcs").GetProperty("npcData").EnumerateArray())
        {
            int id = npc.GetProperty("id").GetInt32();
            if (id < 0) continue;
            yield return $"NPC_{id}";
            if (!npc.TryGetProperty("isTownNpc", out var town) || !town.GetBoolean()) continue;
            string name = npc.GetProperty("bestiaryId").GetString()!;
            name = name switch
            {
                "DD2Bartender" => "Tavernkeep",
                "SantaClaus" => "Santa",
                _ when name.StartsWith("Town", StringComparison.Ordinal) => name[4..],
                _ => name
            };
            string[] variants = npcs.TryGetValue(id, out var data) && data.TryGetProperty("variants", out var list)
                ? list.Deserialize<string[]>()! : ["Default"];
            foreach (string variant in variants)
            foreach (string folder in new[] { "TownNPCs", "TownNPCs/Shimmered" })
            {
                yield return $"{folder}/{name}_{variant}";
                yield return $"{folder}/{name}_{variant}_Party";
            }
        }

        yield return "Background_0";
        foreach (var group in Read("backgroundStyles").EnumerateObject())
        {
            if (!group.Name.EndsWith("Backgrounds", StringComparison.Ordinal)) continue;
            string prefix = group.Name == "underworldBackgrounds" ? "Backgrounds/Underworld " : "Background_";
            foreach (var style in group.Value.EnumerateArray())
            {
                foreach (string key in new[] { "textures", "secondaryTextures" })
                    if (style.TryGetProperty(key, out var layers))
                        foreach (var layer in layers.EnumerateArray())
                            if (layer.GetInt32() >= 0) yield return prefix + layer.GetInt32();
                if (style.TryGetProperty("bottomTexture", out var bottom)) yield return prefix + bottom.GetInt32();
            }
        }
        // Underground transitions in WorldRenderXna.backstyle, plus HellBackStyle 0..2.
        for (int i = 128; i <= 142; i++) yield return $"Background_{i}";
        for (int i = 0; i < 7; i++) yield return $"Tiles_5_{i}";
        for (int i = 0; i < 32; i++)
        {
            yield return $"Tree_Tops_{i}";
            yield return $"Tree_Branches_{i}";
        }
        // Mirror the tile glow indices used by the world renderer.
        foreach (int glow in new[] { 94, 111, 126, 130, 201, 214, 215, 258, 259, 260, 261, 262, 263, 264, 265,
            311, 312, 313, 314, 326, 333, 336, 337, 338, 339, 340, 341, 348, 349, 353, 359, 362, 368, 369, 371 }) yield return $"Glow_{glow}";
        foreach (string name in new[] {
            "Actuator", "WiresNew", "Shroom_Tops", "Crimson_Cactus", "Evil_Cactus", "Good_Cactus",
            "Xmas_0", "Xmas_1", "Xmas_2", "Xmas_3", "Xmas_4", "Liquid_0", "Liquid_1", "Liquid_11", "Liquid_14",
            "Extra_181", "Extra_198", "Gore_706", "Gore_716", "Gore_717", "Gore_943", "Gore_1383"
        }) yield return name;
    }
}
