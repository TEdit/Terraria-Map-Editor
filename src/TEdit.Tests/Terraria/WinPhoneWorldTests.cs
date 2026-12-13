using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Shouldly;

namespace TEdit.Terraria.Tests;

public class WinPhoneWorldTests
{
    private static readonly string V60FixturePath = Path.Combine(AppContext.BaseDirectory, "WorldFiles", "win-phone.world");

    private static readonly string[] V49FixtureCandidates =
    [
        TutorialFixture("Terraria v1.0.0.0"),
        TutorialFixture("Terraria v1.2.4.3")
    ];

    private static string TutorialFixture(string version)
    {
        var path = Path.Combine("_reference_sources", "winphone", version, "Tutorial.world");
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, path);
            if (File.Exists(candidate)) return candidate;
        }

        // The two original v49 tutorials and the checked-in copy are byte-identical.
        return Path.Combine(AppContext.BaseDirectory, "WorldFiles", "tutorial.world");
    }

    [Test]
    public void LoadWorld_WinPhoneV60_ReadsNativeHeader()
    {
        File.Exists(V60FixturePath).ShouldBeTrue($"Missing fixture: {V60FixturePath}");

        var (world, error) = World.LoadWorld(V60FixturePath);

        error.ShouldBeNull();
        world.IsWinPhone.ShouldBeTrue();
        world.Version.ShouldBe((uint)60);
        world.Title.ShouldBe("ZSRR");
        world.TilesWide.ShouldBe(1750);
        world.TilesHigh.ShouldBe(1000);
        world.SpawnX.ShouldBe(250);
        world.SpawnY.ShouldBe(267);
        world.DungeonX.ShouldBe(876);
        world.DungeonY.ShouldBe(298);
        world.Tiles.Length.ShouldBe(1_750_000);
        ContainsActiveTile(world).ShouldBeTrue();
    }

    [Test]
    public void LoadSave_WinPhoneV60_IsByteIdentical()
    {
        AssertLosslessRoundTrip(V60FixturePath, expectedVersion: 60, expectedTitle: "ZSRR", fullLoad: true);
    }

    [Test]
    public void LoadSave_WinPhoneV49Tutorial_IsByteIdentical()
    {
        string[] fixtures = Array.FindAll(V49FixtureCandidates, File.Exists);
        fixtures.Length.ShouldBe(2);
        foreach (string fixture in fixtures)
            AssertLosslessRoundTrip(fixture, expectedVersion: 49, expectedTitle: "Tutorial", fullLoad: true);
    }

    [Test]
    public void ValidateWorldFile_WinPhoneV60_IsValidNativeContainer()
    {
        var status = World.ValidateWorldFile(V60FixturePath);

        status.Version.ShouldBe((uint)60);
        status.IsLegacy.ShouldBeTrue();
        status.IsValid.ShouldBeTrue(status.Message);
        status.IsConsole.ShouldBeFalse();
        status.IsChinese.ShouldBeFalse();
        status.LoaderVersion.ShouldBe((byte)3);
    }

    [Test]
    public void Save_WinPhoneEditedTile_ReloadsChange()
    {
        string[] fixtures = [V60FixturePath, Array.Find(V49FixtureCandidates, File.Exists)!];
        fixtures.ShouldNotContain(path => string.IsNullOrEmpty(path));
        foreach (string fixture in fixtures)
        {
            var (world, error) = World.LoadWorld(fixture);
            error.ShouldBeNull();

            bool expectedWire = !world.Tiles[0, 0].WireRed;
            world.Tiles[0, 0].WireRed = expectedWire;
            string savedPath = Path.Combine(Path.GetTempPath(), $"tedit-winphone-edited-{Guid.NewGuid():N}.world");
            try
            {
                World.Save(world, savedPath);
                var (reloaded, reloadError) = World.LoadWorld(savedPath);

                reloadError.ShouldBeNull();
                reloaded.Tiles[0, 0].WireRed.ShouldBe(expectedWire);
                World.ValidateWorldFile(savedPath).IsValid.ShouldBeTrue();
            }
            finally
            {
                File.Delete(savedPath);
                File.Delete(savedPath + ".tmp");
            }
        }
    }

    [Test]
    public void Save_WinPhoneEditedSections_ReloadChanges()
    {
        var (world, error) = World.LoadWorld(V60FixturePath);
        error.ShouldBeNull();
        world.Chests.ShouldNotBeEmpty();
        world.Signs.ShouldNotBeEmpty();
        world.NPCs.ShouldNotBeEmpty();
        world.CharacterNames.ShouldNotBeEmpty();

        Chest chest = world.Chests[0];
        int itemIndex = 0;
        while (itemIndex < chest.MaxItems && chest.Items[itemIndex].NetId == 0)
            itemIndex++;
        (itemIndex < chest.MaxItems).ShouldBeTrue();

        int expectedStack = chest.Items[itemIndex].StackSize + 1;
        string expectedSign = world.Signs[0].Text + " edited";
        bool expectedHomeless = !world.NPCs[0].IsHomeless;
        string expectedName = world.CharacterNames[0].Name + " Jr.";
        chest.Items[itemIndex].StackSize = expectedStack;
        world.Signs[0].Text = expectedSign;
        world.NPCs[0].IsHomeless = expectedHomeless;
        world.CharacterNames[0].Name = expectedName;

        string savedPath = Path.Combine(Path.GetTempPath(), $"tedit-winphone-sign-{Guid.NewGuid():N}.world");
        try
        {
            World.Save(world, savedPath);
            var (reloaded, reloadError) = World.LoadWorld(savedPath);

            reloadError.ShouldBeNull();
            reloaded.Chests[0].Items[itemIndex].StackSize.ShouldBe(expectedStack);
            reloaded.Signs[0].Text.ShouldBe(expectedSign);
            reloaded.NPCs[0].IsHomeless.ShouldBe(expectedHomeless);
            reloaded.CharacterNames[0].Name.ShouldBe(expectedName);
        }
        finally
        {
            File.Delete(savedPath);
            File.Delete(savedPath + ".tmp");
        }
    }

    [Test]
    public void Save_WinPhoneEditableMetadata_ReloadsChanges()
    {
        string[] fixtures = [V60FixturePath, Array.Find(V49FixtureCandidates, File.Exists)!];
        fixtures.ShouldNotContain(path => string.IsNullOrEmpty(path));

        foreach (string fixture in fixtures)
        {
            var (world, error) = World.LoadWorld(fixture);
            error.ShouldBeNull();

            string expectedTitle = world.Title + " Edit";
            int expectedWorldId = world.WorldId + 1;
            int expectedDungeonX = world.DungeonX - 1;
            int expectedDungeonY = world.DungeonY - 1;
            int expectedSpawnX = world.SpawnX + 1;
            int expectedSpawnY = world.SpawnY + 1;
            double expectedGround = world.GroundLevel + 1;
            double expectedRock = world.RockLevel + 1;
            double expectedTime = world.Time + 1;
            bool expectedDayTime = !world.DayTime;
            int expectedMoonPhase = (world.MoonPhase + 1) % 8;
            bool expectedBloodMoon = !world.BloodMoon;
            bool expectedCrimson = !world.IsCrimson;
            bool expectedRaining = !world.IsRaining;
            int expectedRainTime = world.TempRainTime + 60;
            float expectedMaxRain = world.TempMaxRain == 0.5f ? 0.25f : 0.5f;

            world.Title = expectedTitle;
            world.WorldId = expectedWorldId;
            world.DungeonX = expectedDungeonX;
            world.DungeonY = expectedDungeonY;
            world.SpawnX = expectedSpawnX;
            world.SpawnY = expectedSpawnY;
            world.GroundLevel = expectedGround;
            world.RockLevel = expectedRock;
            world.Time = expectedTime;
            world.DayTime = expectedDayTime;
            world.MoonPhase = expectedMoonPhase;
            world.BloodMoon = expectedBloodMoon;
            if (world.Version >= 58)
            {
                world.IsCrimson = expectedCrimson;
                world.IsRaining = expectedRaining;
                world.TempRainTime = expectedRainTime;
                world.TempMaxRain = expectedMaxRain;
            }

            string savedPath = Path.Combine(
                Path.GetTempPath(), $"tedit-winphone-metadata-{Guid.NewGuid():N}.world");
            try
            {
                World.Save(world, savedPath);
                var (reloaded, reloadError) = World.LoadWorld(savedPath);

                reloadError.ShouldBeNull();
                reloaded.IsWinPhone.ShouldBeTrue();
                reloaded.Title.ShouldBe(expectedTitle);
                reloaded.WorldId.ShouldBe(expectedWorldId);
                reloaded.DungeonX.ShouldBe(expectedDungeonX);
                reloaded.DungeonY.ShouldBe(expectedDungeonY);
                reloaded.SpawnX.ShouldBe(expectedSpawnX);
                reloaded.SpawnY.ShouldBe(expectedSpawnY);
                reloaded.GroundLevel.ShouldBe(expectedGround);
                reloaded.RockLevel.ShouldBe(expectedRock);
                reloaded.Time.ShouldBe(expectedTime);
                reloaded.DayTime.ShouldBe(expectedDayTime);
                reloaded.MoonPhase.ShouldBe(expectedMoonPhase);
                reloaded.BloodMoon.ShouldBe(expectedBloodMoon);
                if (world.Version >= 58)
                {
                    reloaded.IsCrimson.ShouldBe(expectedCrimson);
                    reloaded.IsRaining.ShouldBe(expectedRaining);
                    reloaded.TempRainTime.ShouldBe(expectedRainTime);
                    reloaded.TempMaxRain.ShouldBe(expectedMaxRain);
                }
                World.ValidateWorldFile(savedPath).IsValid.ShouldBeTrue();
            }
            finally
            {
                File.Delete(savedPath);
                File.Delete(savedPath + ".tmp");
            }
        }
    }

    [Test]
    public void Save_WinPhoneProgressionAndWorldState_ReloadsChanges()
    {
        string[] fixtures = [V60FixturePath, Array.Find(V49FixtureCandidates, File.Exists)!];
        fixtures.ShouldNotContain(path => string.IsNullOrEmpty(path));

        foreach (string fixture in fixtures)
        {
            var (world, error) = World.LoadWorld(fixture);
            error.ShouldBeNull();

            world.DownedBoss1EyeofCthulhu = !world.DownedBoss1EyeofCthulhu;
            world.DownedBoss2EaterofWorlds = !world.DownedBoss2EaterofWorlds;
            world.DownedBoss3Skeletron = !world.DownedBoss3Skeletron;
            world.SavedGoblin = !world.SavedGoblin;
            world.SavedWizard = !world.SavedWizard;
            world.SavedMech = !world.SavedMech;
            world.DownedGoblins = !world.DownedGoblins;
            world.DownedClown = !world.DownedClown;
            world.DownedFrost = !world.DownedFrost;
            world.ShadowOrbCount = world.ShadowOrbCount == 2 ? 1 : 2;
            world.ShadowOrbSmashed = true;
            world.SpawnMeteor = !world.SpawnMeteor;
            world.AltarCount += 1;
            world.HardMode = !world.HardMode;
            world.InvasionDelay = world.InvasionDelay == 6 ? 5 : 6;
            world.InvasionSize = world.InvasionSize == 123 ? 122 : 123;
            world.InvasionType = world.InvasionType == 3 ? 1 : 3;
            world.InvasionX = 321;

            if (world.Version >= 58)
            {
                world.DownedQueenBee = !world.DownedQueenBee;
                world.DownedMechBoss1TheDestroyer = !world.DownedMechBoss1TheDestroyer;
                world.DownedMechBoss2TheTwins = !world.DownedMechBoss2TheTwins;
                world.DownedMechBoss3SkeletronPrime = !world.DownedMechBoss3SkeletronPrime;
                world.DownedPlantBoss = !world.DownedPlantBoss;
                world.DownedGolemBoss = !world.DownedGolemBoss;
                world.DownedPirates = !world.DownedPirates;
                world.SavedOreTiersCobalt = world.SavedOreTiersCobalt == 107 ? 221 : 107;
                world.SavedOreTiersMythril = world.SavedOreTiersMythril == 108 ? 222 : 108;
                world.SavedOreTiersAdamantite = world.SavedOreTiersAdamantite == 111 ? 223 : 111;
            }

            string savedPath = Path.Combine(
                Path.GetTempPath(), $"tedit-winphone-state-{Guid.NewGuid():N}.world");
            try
            {
                World.Save(world, savedPath);
                var (reloaded, reloadError) = World.LoadWorld(savedPath);

                reloadError.ShouldBeNull();
                reloaded.DownedBoss1EyeofCthulhu.ShouldBe(world.DownedBoss1EyeofCthulhu);
                reloaded.DownedBoss2EaterofWorlds.ShouldBe(world.DownedBoss2EaterofWorlds);
                reloaded.DownedBoss3Skeletron.ShouldBe(world.DownedBoss3Skeletron);
                reloaded.SavedGoblin.ShouldBe(world.SavedGoblin);
                reloaded.SavedWizard.ShouldBe(world.SavedWizard);
                reloaded.SavedMech.ShouldBe(world.SavedMech);
                reloaded.DownedGoblins.ShouldBe(world.DownedGoblins);
                reloaded.DownedClown.ShouldBe(world.DownedClown);
                reloaded.DownedFrost.ShouldBe(world.DownedFrost);
                reloaded.ShadowOrbSmashed.ShouldBeTrue();
                reloaded.ShadowOrbCount.ShouldBe(world.ShadowOrbCount);
                reloaded.SpawnMeteor.ShouldBe(world.SpawnMeteor);
                reloaded.AltarCount.ShouldBe(world.AltarCount);
                reloaded.HardMode.ShouldBe(world.HardMode);
                reloaded.InvasionDelay.ShouldBe(world.InvasionDelay);
                reloaded.InvasionSize.ShouldBe(world.InvasionSize);
                reloaded.InvasionType.ShouldBe(world.InvasionType);
                reloaded.InvasionX.ShouldBe(world.InvasionX);

                if (world.Version >= 58)
                {
                    reloaded.DownedQueenBee.ShouldBe(world.DownedQueenBee);
                    reloaded.DownedMechBoss1TheDestroyer.ShouldBe(world.DownedMechBoss1TheDestroyer);
                    reloaded.DownedMechBoss2TheTwins.ShouldBe(world.DownedMechBoss2TheTwins);
                    reloaded.DownedMechBoss3SkeletronPrime.ShouldBe(world.DownedMechBoss3SkeletronPrime);
                    reloaded.DownedPlantBoss.ShouldBe(world.DownedPlantBoss);
                    reloaded.DownedGolemBoss.ShouldBe(world.DownedGolemBoss);
                    reloaded.DownedPirates.ShouldBe(world.DownedPirates);
                    reloaded.SavedOreTiersCobalt.ShouldBe(world.SavedOreTiersCobalt);
                    reloaded.SavedOreTiersMythril.ShouldBe(world.SavedOreTiersMythril);
                    reloaded.SavedOreTiersAdamantite.ShouldBe(world.SavedOreTiersAdamantite);
                }
                World.ValidateWorldFile(savedPath).IsValid.ShouldBeTrue();
            }
            finally
            {
                File.Delete(savedPath);
                File.Delete(savedPath + ".tmp");
            }
        }
    }

    [Test]
    public void Save_WinPhoneSparseSections_AddAndRemoveEntries()
    {
        string[] fixtures = [V60FixturePath, Array.Find(V49FixtureCandidates, File.Exists)!];
        fixtures.ShouldNotContain(path => string.IsNullOrEmpty(path));

        foreach (string fixture in fixtures)
        {
            var (world, error) = World.LoadWorld(fixture);
            error.ShouldBeNull();
            world.Chests.ShouldNotBeEmpty();
            world.NPCs.ShouldNotBeEmpty();

            Chest removedChest = world.Chests[0];
            world.Chests.RemoveAt(0);
            int addedChestX = 12;
            int addedChestY = 34;
            while ((removedChest.X == addedChestX && removedChest.Y == addedChestY) ||
                   world.Chests.Any(chest => chest.X == addedChestX && chest.Y == addedChestY))
                addedChestX++;
            Chest addedChest = new(addedChestX, addedChestY) { MaxItems = world.Version < 58 ? 20 : 40 };
            addedChest.Items[0] = new Item(2, 1, 0);
            world.Chests.Add(addedChest);

            if (world.Signs.Count > 0)
                world.Signs.RemoveAt(0);
            world.Signs.Add(new Sign(14, 36, "Windows Phone sign"));

            world.NPCs.RemoveAt(0);
            world.NPCs.Add(new NPC
            {
                SpriteId = 17,
                Position = new Vector2FloatObservable(160, 320),
                IsHomeless = false,
                Home = new Vector2Int32Observable(10, 20),
            });

            string savedPath = Path.Combine(
                Path.GetTempPath(), $"tedit-winphone-sections-{Guid.NewGuid():N}.world");
            try
            {
                World.Save(world, savedPath);
                var (reloaded, reloadError) = World.LoadWorld(savedPath);

                reloadError.ShouldBeNull();
                reloaded.Chests.ShouldNotContain(chest =>
                    chest.X == removedChest.X && chest.Y == removedChest.Y);
                Chest reloadedChest = reloaded.Chests.Where(chest =>
                    chest.X == addedChest.X && chest.Y == addedChest.Y).ShouldHaveSingleItem();
                reloadedChest.Items[0].StackSize.ShouldBe(2);
                reloaded.Signs.ShouldContain(sign =>
                    sign.X == 14 && sign.Y == 36 && sign.Text == "Windows Phone sign");
                reloaded.NPCs.ShouldContain(npc =>
                    npc.SpriteId == 17 && npc.Home.X == 10 && npc.Home.Y == 20);
            }
            finally
            {
                File.Delete(savedPath);
                File.Delete(savedPath + ".tmp");
            }
        }
    }

    [Test]
    public async Task SaveAsWinPhone_DesktopWorld_AppliesNativeCompatibilityLimits()
    {
        World world = new(40, 60, new string('T', 200))
        {
            Tiles = new Tile[60, 40],
        };
        world.Tiles[1, 1] = new Tile
        {
            IsActive = true,
            Type = 600,
            Wall = 300,
            LiquidAmount = 255,
            LiquidType = LiquidType.Shimmer,
        };
        Chest chest = new(2, 2) { MaxItems = 40 };
        chest.Items[0] = new Item(50_000, 1, 0);
        world.Chests.Add(chest);
        world.NPCs.Add(new NPC { SpriteId = 300 });

        string savedPath = Path.Combine(Path.GetTempPath(), $"tedit-winphone-converted-{Guid.NewGuid():N}.world");
        try
        {
            await World.SaveWinPhoneAsync(world, savedPath);
            var (reloaded, error) = World.LoadWorld(savedPath);

            error.ShouldBeNull();
            world.IsWinPhone.ShouldBeTrue();
            world.Version.ShouldBe((uint)60);
            reloaded.IsWinPhone.ShouldBeTrue();
            reloaded.Version.ShouldBe((uint)60);
            reloaded.Title.Length.ShouldBe(128);
            reloaded.Tiles[1, 1].IsActive.ShouldBeFalse();
            reloaded.Tiles[1, 1].Wall.ShouldBe((ushort)0);
            reloaded.Tiles[1, 1].LiquidAmount.ShouldBe((byte)0);
            reloaded.Chests[0].Items[0].StackSize.ShouldBe(short.MaxValue);
            reloaded.NPCs.ShouldBeEmpty();
            World.ValidateWorldFile(savedPath).IsValid.ShouldBeTrue();

            World.Save(world, savedPath);
            World.ValidateWorldFile(savedPath).IsValid.ShouldBeTrue();
        }
        finally
        {
            File.Delete(savedPath);
            File.Delete(savedPath + ".tmp");
        }
    }

    [Test]
    public void SaveAsWinPhone_ExpandedWorldMaximum_IsEnforced()
    {
        World tooWide = new(1, World.WinPhoneMaxWorldWidth + 1, "Too wide");
        using MemoryStream output = new();

        var error = Should.Throw<Exception>(() =>
            World.SaveWinPhoneConverted(tooWide, output));

        error.ShouldBeOfType<NotSupportedException>();
        error.Message.ShouldContain("4200 × 1200", Case.Sensitive);
    }

    [Test]
    public void Reconstruct_WinPhoneDecodedSections_DoesNotCopyCachedSectionBytes()
    {
        string[] fixtures = [V60FixturePath, .. Array.FindAll(V49FixtureCandidates, File.Exists)];
        fixtures.Length.ShouldBe(3);

        foreach (string fixture in fixtures)
        {
            byte[] expected = File.ReadAllBytes(fixture);
            var (world, error) = World.LoadWorld(fixture);
            error.ShouldBeNull();

            Array.Fill(
                world.WinPhoneSourceData!,
                (byte)0xA5,
                0,
                world.WinPhoneParsedLength);

            using MemoryStream output = new(expected.Length);
            World.SaveWinPhoneReconstructed(world, output);
            output.ToArray().ShouldBe(expected);
        }
    }

    private static void AssertLosslessRoundTrip(
        string fixture,
        uint expectedVersion,
        string expectedTitle,
        bool fullLoad)
    {
        byte[] expected = File.ReadAllBytes(fixture);
        var (world, error) = World.LoadWorld(fixture, headersOnly: !fullLoad);

        error.ShouldBeNull();
        world.IsWinPhone.ShouldBeTrue();
        world.Version.ShouldBe(expectedVersion);
        world.Title.ShouldBe(expectedTitle);

        if (fullLoad)
        {
            world.Chests.ShouldNotBeEmpty();
            if (expectedVersion < 50)
                world.Signs.ShouldBeEmpty();
            else
                world.Signs.ShouldNotBeEmpty();
            world.NPCs.Count.ShouldBe(expectedVersion < 50 ? 2 : 1);
            world.CharacterNames.Count.ShouldBe(expectedVersion < 50 ? 10 : 18);
            world.WinPhoneMetadataPrimitives!.Length.ShouldBe(expectedVersion < 50 ? 35 : 79);
            world.WinPhoneParsedLength.ShouldBe(expectedVersion < 50 ? 201_842 : expected.Length);
        }

        using var output = new MemoryStream(expected.Length);
        World.SaveWinPhoneUnchanged(world, output);

        output.ToArray().ShouldBe(expected);

        if (fullLoad)
        {
            string savedPath = Path.Combine(Path.GetTempPath(), $"tedit-winphone-{Guid.NewGuid():N}.world");
            try
            {
                World.Save(world, savedPath);
                File.ReadAllBytes(savedPath).ShouldBe(expected);
            }
            finally
            {
                File.Delete(savedPath);
                File.Delete(savedPath + ".tmp");
            }
        }
    }

    private static bool ContainsActiveTile(World world)
    {
        for (int x = 0; x < world.TilesWide; x++)
        for (int y = 0; y < world.TilesHigh; y++)
            if (world.Tiles[x, y].IsActive)
                return true;
        return false;
    }
}
