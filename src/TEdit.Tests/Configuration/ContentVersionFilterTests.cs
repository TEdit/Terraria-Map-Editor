using System;
using System.Linq;
using Shouldly;
using TEdit.Configuration;
using TEdit.Geometry;
using TEdit.Terraria;
using Xunit;

namespace TEdit.Tests.Configuration;

/// <summary>
/// ContentVersionFilter is static, so these tests run serially inside this class and restore the
/// filter afterwards. The version is chosen via SelectedVersionOverride; the user's settings file is
/// never read or written.
/// </summary>
public class ContentVersionFilterTests : IDisposable
{
    public ContentVersionFilterTests()
    {
        WorldConfiguration.Initialize();
    }

    public void Dispose()
    {
        ContentVersionFilter.SelectedVersionOverride = null;
        ContentVersionFilter.SetOpenWorldVersion(null);
        ContentVersionFilter.Reset();
    }

    private static void Select(string version)
    {
        ContentVersionFilter.SelectedVersionOverride = version;
        ContentVersionFilter.Reset();
    }

    private static Vector2Short StyleUV(int tileId, string frameName)
    {
        var frame = WorldConfiguration.TileProperties[tileId].Frames.First(f => f.Name == frameName);
        return frame.UV;
    }

    [Fact]
    public void Latest_HidesNothing()
    {
        Select(ContentVersionFilter.Latest);

        ContentVersionFilter.IsActive.ShouldBeFalse();
        ContentVersionFilter.IsTileAllowed(752).ShouldBeTrue();
        ContentVersionFilter.IsWallAllowed(366).ShouldBeTrue();
        ContentVersionFilter.IsItemAllowed(6000).ShouldBeTrue();
        ContentVersionFilter.IsSpriteStyleAllowed(10, StyleUV(10, "Aetherium Door")).ShouldBeTrue();
    }

    [Fact]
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

    [Fact]
    public void ModContentAboveLatestVanillaLimit_IsAlwaysShown()
    {
        Select("1.2.4.1");

        var latest = WorldConfiguration.SaveConfiguration.GetData(WorldConfiguration.SaveConfiguration.GetMaxVersion());

        ContentVersionFilter.IsTileAllowed(latest.MaxTileId + 1).ShouldBeTrue();
        ContentVersionFilter.IsWallAllowed(latest.MaxWallId + 1).ShouldBeTrue();
        ContentVersionFilter.IsItemAllowed(latest.MaxItemId + 1).ShouldBeTrue();
    }

    [Fact]
    public void NewStylesInOldTile_AreHidden_OldStylesKept()
    {
        Select("1.4.4.9");

        // Tile 10 (Doors) exists in 1.4.4.9, but Aetherium Door was added in 1.4.5.
        ContentVersionFilter.IsSpriteStyleAllowed(10, StyleUV(10, "Aetherium Door")).ShouldBeFalse();
        ContentVersionFilter.IsSpriteStyleAllowed(10, StyleUV(10, "Wooden Door")).ShouldBeTrue();
    }

    [Theory]
    [InlineData("1.4.4.9", true)]
    [InlineData("1.3.5.3", false)]
    public void ParentheticalStyleName_IsDatedByExactName(string version, bool expectedAllowed)
    {
        Select(version);

        // "Music Box (Aether)" is a 1.4.4 item; its base name "Music Box" is ancient and must not date it.
        ContentVersionFilter.IsSpriteStyleAllowed(139, StyleUV(139, "Music Box (Aether)")).ShouldBe(expectedAllowed);
    }

    [Fact]
    public void OldTileWhoseItemsAreAllNewer_KeepsEveryStyle()
    {
        Select("1.4.4.9");

        // Altars are ancient tiles; only their placeable items arrived in 1.4.5.
        ContentVersionFilter.IsSpriteStyleAllowed(26, StyleUV(26, "Demon Altar")).ShouldBeTrue();
        ContentVersionFilter.IsSpriteStyleAllowed(26, StyleUV(26, "Crimson Altar")).ShouldBeTrue();
    }

    [Fact]
    public void MatchOpenWorld_FollowsTheOpenWorldsSaveVersion()
    {
        Select(ContentVersionFilter.MatchWorld);

        // No world open: nothing to match, everything shown.
        ContentVersionFilter.SetOpenWorldVersion(null);
        ContentVersionFilter.IsActive.ShouldBeFalse();

        // Save version 279 = 1.4.4.9.
        ContentVersionFilter.SetOpenWorldVersion(279);
        ContentVersionFilter.IsActive.ShouldBeTrue();
        ContentVersionFilter.IsTileAllowed(692).ShouldBeTrue();
        ContentVersionFilter.IsTileAllowed(693).ShouldBeFalse();

        // A world saved by the newest known version needs no filtering.
        ContentVersionFilter.SetOpenWorldVersion((uint)WorldConfiguration.SaveConfiguration.GetMaxVersion());
        ContentVersionFilter.IsActive.ShouldBeFalse();
    }
}
