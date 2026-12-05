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
}
