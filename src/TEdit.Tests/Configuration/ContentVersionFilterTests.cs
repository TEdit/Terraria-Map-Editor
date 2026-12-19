using System;
using System.Linq;
using Shouldly;
using TEdit.Configuration;
using TEdit.Geometry;
using TEdit.Terraria;
using TEdit.Tests.Scripting;
using TEdit.ViewModel;

namespace TEdit.Tests.Configuration;

[NotInParallel]
public class ContentVersionFilterTests : IDisposable
{
    public ContentVersionFilterTests()
    {
        WorldConfiguration.Initialize();
    }

    private readonly UserSettings _settings = new();

    public void Dispose() => Apply(null);

    private void Apply(World? world, bool? locked = null, string? version = null) =>
        ProductionExecutionTests.Ui.Value.Invoke(() =>
            ContentVersionFilter.Apply(world, new(locked, version), _settings.FilterVanillaWorldContent, _settings.FilterTModLoaderWorldContent));

    private void Select(string version) => Apply(new World(), false, version);

    private static Vector2Short StyleUV(int tileId, string frameName)
    {
        var frame = WorldConfiguration.TileProperties[tileId].Frames!.First(f => f.Name == frameName);
        return frame.UV;
    }

    [Test]
    public void Latest_HidesNothing()
    {
        Select(ContentVersionFilter.Latest);

        ContentVersionFilter.IsActive.ShouldBeFalse();
        ContentVersionFilter.IsTileAllowed(752).ShouldBeTrue();
        ContentVersionFilter.IsWallAllowed(366).ShouldBeTrue();
        ContentVersionFilter.IsItemAllowed(6000).ShouldBeTrue();
        ContentVersionFilter.IsSpriteStyleAllowed(10, StyleUV(10, "Aetherium Door")).ShouldBeTrue();
    }

    [Test]
    public void Version1449_UsesVersionsJsonLimits()
    {
        Select("1.4.4.9");

        ContentVersionFilter.IsActive.ShouldBeTrue();

        ContentVersionFilter.IsTileAllowed(692).ShouldBeTrue();
        ContentVersionFilter.IsTileAllowed(693).ShouldBeFalse();

        ContentVersionFilter.IsWallAllowed(346).ShouldBeTrue();
        ContentVersionFilter.IsWallAllowed(347).ShouldBeFalse();

        ContentVersionFilter.IsItemAllowed(5455).ShouldBeTrue();
        ContentVersionFilter.IsItemAllowed(5456).ShouldBeFalse();
    }

    [Test]
    public void ModContentAboveLatestVanillaLimit_IsAlwaysShown()
    {
        Select("1.2.4.1");

        var latest = WorldConfiguration.SaveConfiguration.GetData(WorldConfiguration.SaveConfiguration.GetMaxVersion());

        ContentVersionFilter.IsTileAllowed(latest.MaxTileId + 1).ShouldBeTrue();
        ContentVersionFilter.IsWallAllowed(latest.MaxWallId + 1).ShouldBeTrue();
        ContentVersionFilter.IsItemAllowed(latest.MaxItemId + 1).ShouldBeTrue();
    }

    [Test]
    public void NewStylesInOldTile_AreHidden_OldStylesKept()
    {
        Select("1.4.4.9");

        // Tile 10 (Doors) exists in 1.4.4.9, but Aetherium Door was added in 1.4.5.
        ContentVersionFilter.IsSpriteStyleAllowed(10, StyleUV(10, "Aetherium Door")).ShouldBeFalse();
        ContentVersionFilter.IsSpriteStyleAllowed(10, StyleUV(10, "Wooden Door")).ShouldBeTrue();
    }

    [Test]
    [Arguments("1.4.4.9", true)]
    [Arguments("1.3.5.3", false)]
    public void ParentheticalStyleName_IsDatedByExactName(string version, bool expectedAllowed)
    {
        Select(version);

        // "Music Box (Aether)" is a 1.4.4 item; its base name "Music Box" is ancient and must not date it.
        ContentVersionFilter.IsSpriteStyleAllowed(139, StyleUV(139, "Music Box (Aether)")).ShouldBe(expectedAllowed);
    }

    [Test]
    public void OldTileWhoseItemsAreAllNewer_KeepsEveryStyle()
    {
        Select("1.4.4.9");

        // Altars are ancient tiles; only their placeable items arrived in 1.4.5.
        ContentVersionFilter.IsSpriteStyleAllowed(26, StyleUV(26, "Demon Altar")).ShouldBeTrue();
        ContentVersionFilter.IsSpriteStyleAllowed(26, StyleUV(26, "Crimson Altar")).ShouldBeTrue();
    }

    [Test]
    public void MatchOpenWorld_FollowsTheOpenWorldsSaveVersion()
    {
        Apply(null, true);
        ContentVersionFilter.IsActive.ShouldBeFalse();

        // Save version 279 = 1.4.4.9.
        Apply(new World { Version = 279 }, true);
        ContentVersionFilter.IsActive.ShouldBeTrue();
        ContentVersionFilter.IsTileAllowed(692).ShouldBeTrue();
        ContentVersionFilter.IsTileAllowed(693).ShouldBeFalse();

        // A world saved by the newest known version needs no filtering.
        Apply(new World { Version = (uint)WorldConfiguration.SaveConfiguration.GetMaxVersion() }, true);
        ContentVersionFilter.IsActive.ShouldBeFalse();
    }

    [Test]
    public void SameSaveVersion_UsesEachWorldsDefaultAndOverride()
    {
        var modded = new World { Version = 279, IsTModLoader = true };
        var vanilla = new World { Version = 279 };

        Apply(modded);
        ContentVersionFilter.SelectedVersion.ShouldBe(ContentVersionFilter.MatchWorld);
        ContentVersionFilter.IsTileAllowed(693).ShouldBeFalse();

        Apply(vanilla);
        ContentVersionFilter.SelectedVersion.ShouldBe(ContentVersionFilter.Latest);
        ContentVersionFilter.IsTileAllowed(693).ShouldBeTrue();

        _settings.FilterVanillaWorldContent = true;
        _settings.FilterTModLoaderWorldContent = false;
        Apply(vanilla);
        ContentVersionFilter.IsTileAllowed(693).ShouldBeFalse();
        Apply(modded);
        ContentVersionFilter.IsTileAllowed(693).ShouldBeTrue();
    }

    [Test]
    public void LockTakesPriorityOverManualSelection_AndUnlockedFallsBackToLatest()
    {
        var world = new World { Version = 279, IsTModLoader = true };
        Apply(world, true, "1.3.5.3");
        ContentVersionFilter.IsTileAllowed(692).ShouldBeTrue();
        ContentVersionFilter.IsTileAllowed(693).ShouldBeFalse();
        Apply(world, false, "1.3.5.3");
        ContentVersionFilter.IsTileAllowed(692).ShouldBeFalse();
        Apply(world, false);
        ContentVersionFilter.IsActive.ShouldBeFalse();
        Apply(world, false, "obsolete");
        ContentVersionFilter.IsActive.ShouldBeFalse();
    }

    [Test]
    public void ModdedWorld_DefaultTracksTheLoadedVersion()
    {
        var versions = WorldConfiguration.SaveConfiguration;
        var old = new World { IsTModLoader = true, Version = versions.GameVersionToSaveVersion["1.3.5.3"] };
        Apply(old);
        ContentVersionFilter.IsTileAllowed(470).ShouldBeFalse();
        Apply(new World { IsTModLoader = true, Version = 279 });
        ContentVersionFilter.IsTileAllowed(470).ShouldBeTrue();
        Apply(null);
        ContentVersionFilter.IsActive.ShouldBeFalse();
    }

    [Test]
    public void PlatformPickerAndNamedVariants_RespectTheWorldVersion()
    {
        Select("1.4.4.9");
        var platform = WorldConfiguration.PlatformProperties.Single(f => f.Name == "Boulder Platform");
        ContentVersionFilter.IsAllowed(platform).ShouldBeFalse();
        var banner = WorldConfiguration.TileProperties[91].Frames!.Single(f => f.Variety == "Water Bolt Mimic Banner");
        ContentVersionFilter.IsSpriteStyleAllowed(91, banner.UV).ShouldBeFalse();
    }

    [Test]
    public async Task WorldSwitch_RestoresLockAndSpecificVersionAlongsideCameraState()
    {
        await ProductionExecutionTests.Ui.Value.InvokeAsync(() =>
        {
            var vm = new WorldViewModel { IsAutoSaveEnabled = false };
            var settings = UserSettingsService.Current;
            bool previous = settings.FilterTModLoaderWorldContent;
            const string first = "ContentVersionFilterTests/first.wld";
            const string second = "ContentVersionFilterTests/second.wld";
            var world = ExecutionWorldFixture.Create();
            world.Version = 279;
            world.IsTModLoader = true;
            var other = ExecutionWorldFixture.Create();
            other.Version = 279;
            other.IsTModLoader = true;

            try
            {
                settings.FilterTModLoaderWorldContent = true;
                WorldViewStateManager.SaveContentVersion(first, null);
                WorldViewStateManager.SaveContentVersion(second, null);
                vm.CurrentFile = first;
                vm.CurrentWorld = world;
                vm.LockToWorldVersion.ShouldBeTrue();
                vm.CanSelectContentVersion.ShouldBeFalse();
                vm.ContentVersionLabel.ShouldBe("1.4.4.9");
                vm.SpecificContentVersion = "1.3.5.3";
                vm.SpecificContentVersion.ShouldBe(ContentVersionFilter.Latest);

                vm.LockToWorldVersion = false;
                vm.SpecificContentVersion = "1.3.5.3";
                WorldViewStateManager.SaveState(first, 1, 2, 3);
                vm.CurrentFile = second;
                vm.CurrentWorld = other;
                vm.LockToWorldVersion.ShouldBeTrue();
                vm.SpecificContentVersion.ShouldBe(ContentVersionFilter.Latest);

                vm.CurrentFile = first;
                vm.CurrentWorld = world;
                vm.LockToWorldVersion.ShouldBeFalse();
                vm.SpecificContentVersion.ShouldBe("1.3.5.3");
                vm.LockToWorldVersion = true;
                vm.ContentVersionLabel.ShouldBe("1.4.4.9");
                vm.LockToWorldVersion = false;
                vm.ContentVersionLabel.ShouldBe("1.3.5.3");
                WorldViewStateManager.GetState(first).Zoom.ShouldBe(3);
            }
            finally
            {
                vm.CurrentWorld = null;
                settings.FilterTModLoaderWorldContent = previous;
                WorldViewStateManager.SaveContentVersion(first, null);
            }
        });
    }
}
