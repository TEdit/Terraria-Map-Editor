using System.Text.Json;
using Shouldly;
using TEdit.Configuration;
using Xunit;

namespace TEdit.Tests.Configuration;

public class UserSettingsTests
{
    [Fact]
    public void ShowTextures_DefaultsToTrueForExistingSettings()
    {
        var settings = JsonSerializer.Deserialize<UserSettings>("{}");

        settings.ShouldNotBeNull();
        settings.ShowTextures.ShouldBeTrue();
    }

    [Fact]
    public void TextureSettingsSurviveSerialization()
    {
        var json = JsonSerializer.Serialize(new UserSettings { ShowTextures = false, TextureVisibilityZoomLevel = 9f });
        var settings = JsonSerializer.Deserialize<UserSettings>(json);

        settings.ShouldNotBeNull();
        settings.ShowTextures.ShouldBeFalse();
        settings.TextureVisibilityZoomLevel.ShouldBe(9f);
    }

    [Fact]
    public void ShowSplashScreen_DefaultsToTrue_WhenSettingIsMissing()
    {
        var settings = JsonSerializer.Deserialize<UserSettings>("{}");

        settings.ShouldNotBeNull();
        settings.ShowSplashScreen.ShouldBeTrue();
    }

    [Fact]
    public void ShowSplashScreen_CanBeDisabledAndSerialized()
    {
        var json = JsonSerializer.Serialize(new UserSettings { ShowSplashScreen = false });
        var settings = JsonSerializer.Deserialize<UserSettings>(json);

        settings.ShouldNotBeNull();
        settings.ShowSplashScreen.ShouldBeFalse();
    }

    [Fact]
    public void GridSettings_DefaultToOneTileGridAtOrigin_WhenMissing()
    {
        var settings = JsonSerializer.Deserialize<UserSettings>("{}");

        settings.ShouldNotBeNull();
        settings.GridSpacingX.ShouldBe(1);
        settings.GridSpacingY.ShouldBe(1);
        settings.GridOffsetX.ShouldBe(0);
        settings.GridOffsetY.ShouldBe(0);
    }

    [Fact]
    public void GridSettings_SurviveSerialization()
    {
        var json = JsonSerializer.Serialize(new UserSettings { GridSpacingX = 10, GridSpacingY = 3, GridOffsetX = -4, GridOffsetY = 7 });
        var settings = JsonSerializer.Deserialize<UserSettings>(json);

        settings.ShouldNotBeNull();
        settings.GridSpacingX.ShouldBe(10);
        settings.GridSpacingY.ShouldBe(3);
        settings.GridOffsetX.ShouldBe(-4);
        settings.GridOffsetY.ShouldBe(7);
    }

    [Fact]
    public void GridSettings_ClampOutOfRangePersistedValues()
    {
        var settings = JsonSerializer.Deserialize<UserSettings>(
            """{"GridSpacingX":0,"GridSpacingY":100000,"GridOffsetX":-100000,"GridOffsetY":100000}""");

        settings.ShouldNotBeNull();
        settings.GridSpacingX.ShouldBe(1);
        settings.GridSpacingY.ShouldBe(256);
        settings.GridOffsetX.ShouldBe(-255);
        settings.GridOffsetY.ShouldBe(255);
    }
}
