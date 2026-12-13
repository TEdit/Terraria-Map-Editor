using Shouldly;
using System.Text;
using TEdit.Terraria.Player;

namespace TEdit.Terraria.Tests;

public class ContributionRegressionTests
{
    [Test]
    public void DowngradeNpcFiltering_DoesNotDropLaterSupportedNpcs()
    {
        const int version = 230;
        int unsupported = WorldConfiguration.SaveConfiguration.GetData(version).MaxNpcId + 1;
        byte[] Save(bool preserveAll, params int[] ids)
        {
            var world = new World { Version = version };
            foreach (int id in ids)
            {
                world.NPCs.Add(new NPC { SpriteId = id, Name = "npc", DisplayName = "npc", Position = new Vector2FloatObservable(1, 2), Home = new Vector2Int32Observable(3, 4) });
                world.Mobs.Add(new NPC { SpriteId = id, Position = new Vector2FloatObservable(1, 2) });
            }
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            World.SaveNPCs(world, writer, version, preserveAll);
            return stream.ToArray();
        }
        Save(false, 22, unsupported, 17).ShouldBe(Save(false, 22, 17));
        (Save(true, 22, unsupported, 17).Length > Save(false, 22, 17).Length).ShouldBeTrue();
    }

    [Test]
    public void LoadedEmptyHatRack_HasIndependentModItemSlots()
    {
        // Reference TEHatRack: type, id, x, y, then a zero occupied-slot bitmask.
        byte[] data = [(byte)TileEntityType.HatRack, 0, 0, 0, 0, 10, 0, 10, 0, 0];
        using var reader = new BinaryReader(new MemoryStream(data));
        var entity = new TileEntity();
        entity.Load(reader, 325);
        entity.Items[1].ShouldNotBeSameAs(entity.Items[0]);
        entity.Dyes[1].ShouldNotBeSameAs(entity.Dyes[0]);
        entity.Items[0].ModName = "TestMod";
        entity.Items[0].ModItemName = "Hat";
        entity.Items[1].IsModItem.ShouldBeFalse();
        var copy = entity.Copy();
        copy.Items[0].ShouldNotBeSameAs(entity.Items[0]);
        copy.Items[0].IsModItem.ShouldBeTrue();
        copy.Items[1].IsModItem.ShouldBeFalse();
    }

    [Test]
    [Arguments(215)]
    [Arguments(216)]
    [Arguments(325)]
    public void Signs_CountAndRecordsMatchTerraria(int version)
    {
        // Terraria 1.4.5.8 WorldFile.SaveSigns excludes null text from BOTH passes.
        var signs = new List<Sign> { new(1, 2, "first"), new(3, 4, null!), new(5, 6, "") };
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        World.SaveSigns(signs, writer, version);
        writer.Write(0x12345678);
        stream.Position = 0;
        using var reader = new BinaryReader(stream);
        reader.ReadInt16().ShouldBe((short)2);
        reader.ReadString().ShouldBe("first");
        reader.ReadInt32().ShouldBe(1);
        reader.ReadInt32().ShouldBe(2);
        reader.ReadString().ShouldBe("");
        reader.ReadInt32().ShouldBe(5);
        reader.ReadInt32().ShouldBe(6);
        reader.ReadInt32().ShouldBe(0x12345678);
        stream.Position.ShouldBe(stream.Length);
    }

    [Test]
    public void Signs_LegacyLimitCountsOnlyWrittenRecords()
    {
        var signs = Enumerable.Range(0, 1005).Select(i => new Sign(i, 0, i < 5 ? null! : "s")).ToList();
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        World.SaveSigns(signs, writer, 215);
        stream.Position = 0;
        using var reader = new BinaryReader(stream);
        reader.ReadInt16().ShouldBe((short)1000);
        for (int i = 5; i < 1005; i++)
        {
            reader.ReadString().ShouldBe("s");
            reader.ReadInt32().ShouldBe(i);
            reader.ReadInt32().ShouldBe(0);
        }
        stream.Position.ShouldBe(stream.Length);
    }

    [Test]
    [Arguments((int)TileType.HatRack)]
    [Arguments((int)TileType.DisplayDoll)]
    public void EntitySlots_DoNotShareMutableItems(int tileType)
    {
        var entity = TileEntity.CreateForTile(new Tile { IsActive = true, Type = (ushort)tileType }, 10, 10, 0);
        entity.Items[1].ShouldNotBeSameAs(entity.Items[0]);
        entity.Dyes[1].ShouldNotBeSameAs(entity.Dyes[0]);
        entity.Items[0].Id = 42;
        entity.Items[1].Id.ShouldBe((short)0);
        entity.Dyes[0].Id = 1007;
        entity.Dyes[1].Id.ShouldBe((short)0);
    }

    [Test]
    [Arguments(317)]
    [Arguments(321)]
    [Arguments(322)]
    [Arguments(323)]
    [Arguments(324)]
    [Arguments(326)]
    public void PlayerEquipment_MatchesReferenceWireLayout(int version)
    {
        // Independently parse the changed sections using Terraria Player.Deserialize,
        // EquipmentLoadout.Deserialize and Item.DeserializeFrom version gates.
        var player = new PlayerCharacter { Name = "reference", Version = version, UsedAegisCrystal = true };
        player.Armor[0] = new PlayerItem(88, 1, 15, true);
        player.Dye[0] = new PlayerItem(1007, 1, 0, true);
        player.Loadouts[1].Armor[0] = new PlayerItem(90, 1, 3, true);
        using var stream = new MemoryStream();
        PlayerFile.Save(stream, player);
        using var reader = new BinaryReader(stream, Encoding.UTF8, true);
        stream.Position = 24; // version, metadata magic, revision, favorite
        reader.ReadString().ShouldBe("reference");
        stream.Position += 1 + 8 + 4 + 1 + 1 + 2 + 1 + 1 + 16; // core, appearance, stats
        stream.Position += 4; // extra accessory, two torch flags, bread
        if (version >= 324) reader.ReadBoolean().ShouldBeFalse();
        reader.ReadBoolean().ShouldBeTrue(); // Aegis must not shift into the reserved flag
        stream.Position += 5 + 1 + 12 + 21; // remaining permanent flags, DD2, counters, RGB colors
        for (int i = 0; i < 30; i++)
        {
            reader.ReadInt32().ShouldBe(i == 0 ? 88 : i == 20 ? 1007 : 0);
            ((int)reader.ReadByte()).ShouldBe(i == 0 ? 15 : 0);
            if (version >= 322) reader.ReadBoolean().ShouldBe(i is 0 or 20);
        }

        int loadoutLength = 3 * (30 * (version >= 322 ? 10 : 9) + 10);
        stream.Position = stream.Length - 13 - loadoutLength - 4; // empty refunds/dialogues, voice
        reader.ReadInt32().ShouldBe(0);
        for (int set = 0; set < 3; set++)
        {
            for (int slot = 0; slot < 30; slot++)
            {
                bool populated = set == 1 && slot == 0;
                reader.ReadInt32().ShouldBe(populated ? 90 : 0);
                reader.ReadInt32().ShouldBe(populated ? 1 : 0);
                ((int)reader.ReadByte()).ShouldBe(populated ? 3 : 0);
                if (version >= 322) reader.ReadBoolean().ShouldBe(populated);
            }
            for (int i = 0; i < 10; i++) reader.ReadBoolean().ShouldBeFalse();
        }
        stream.Position.ShouldBe(stream.Length - 13);
        stream.Position = 0;
        var loaded = PlayerFile.Load(stream);
        loaded.Version.ShouldBe(version);
        loaded.Armor[0].NetId.ShouldBe(88);
        loaded.Armor[0].Favorited.ShouldBe(version >= 322);
        loaded.Loadouts[1].Armor[0].Favorited.ShouldBe(version >= 322);
        stream.Position.ShouldBe(stream.Length);
    }
}
