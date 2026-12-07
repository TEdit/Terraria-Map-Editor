using System.Text.Json;
using System.Text.Json.Serialization;
using Shouldly;
using TEdit.Configuration;
using TEdit.Tests.Scripting;
using TEdit.ViewModel;
using Xunit;

namespace TEdit.Tests.Configuration;

[Collection("Production editor")]
public class UserSettingsTests
{
    [Fact]
    public void SidebarPanels_DefaultToVisibleForExistingSettings()
    {
        var settings = JsonSerializer.Deserialize<UserSettings>("{}");

        settings.ShouldNotBeNull();
        Enum.GetValues<SidebarTab>().ShouldAllBe(panel => settings.IsSidebarPanelVisible(panel));
    }

    [Fact]
    public void SidebarPanelPreferencesRoundTripAndRequiredPanelsStayVisible()
    {
        var options = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } };
        var settings = JsonSerializer.Deserialize<UserSettings>(
            """{"HiddenSidebarPanels":["WorldProperties","Sprites","Clipboard","Find","Find"]}""", options);

        settings.ShouldNotBeNull();
        settings.SetSidebarPanelVisible(SidebarTab.Sprites, false);
        settings.SetSidebarPanelVisible(SidebarTab.History, false);
        var restored = JsonSerializer.Deserialize<UserSettings>(JsonSerializer.Serialize(settings, options), options);

        restored.ShouldNotBeNull();
        restored.HiddenSidebarPanels.ShouldBe(new[] { SidebarTab.Find, SidebarTab.History });
        restored.IsSidebarPanelVisible(SidebarTab.WorldProperties).ShouldBeTrue();
        restored.IsSidebarPanelVisible(SidebarTab.Sprites).ShouldBeTrue();
        restored.IsSidebarPanelVisible(SidebarTab.Clipboard).ShouldBeTrue();
        restored.SetSidebarPanelVisible(SidebarTab.Find, true);
        restored.IsSidebarPanelVisible(SidebarTab.Find).ShouldBeTrue();
    }

    [Fact]
    public void SidebarPanelOrderNormalizesAndRoundTripsWithoutSorting()
    {
        var options = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } };
        var settings = JsonSerializer.Deserialize<UserSettings>(
            """{"SidebarPanelOrder":["Sprites","Find","Sprites","WorldProperties",999]}""", options);
        var restored = JsonSerializer.Deserialize<UserSettings>(JsonSerializer.Serialize(settings, options), options);

        restored.ShouldNotBeNull();
        restored.SidebarPanelOrder.ShouldBe(new[] { SidebarTab.Sprites, SidebarTab.Find, SidebarTab.WorldProperties });
        restored.HiddenSidebarPanels.ShouldBeEmpty();
    }

    [Fact]
    public void WindowPlacement_DefaultsToRemembering_WhenSettingsAreMissing()
    {
        var settings = JsonSerializer.Deserialize<UserSettings>("{}");

        settings.ShouldNotBeNull();
        settings.WindowLaunchMode.ShouldBe(WindowLaunchMode.RememberLastPosition);
        settings.MainWindowBounds.ShouldBeNull();
    }

    [Theory]
    [InlineData(WindowLaunchMode.Default, false)]
    [InlineData(WindowLaunchMode.CenterScreen, false)]
    [InlineData(WindowLaunchMode.Maximized, true)]
    [InlineData(WindowLaunchMode.RememberLastPosition, true)]
    public void WindowPlacementAndLaunchModeSurviveSerialization(WindowLaunchMode mode, bool maximized)
    {
        var bounds = new WindowBounds(-1425, 175, 1200, 800, IsMaximized: maximized);
        var json = JsonSerializer.Serialize(new UserSettings { WindowLaunchMode = mode, MainWindowBounds = bounds });

        var settings = JsonSerializer.Deserialize<UserSettings>(json);

        settings.ShouldNotBeNull();
        settings.WindowLaunchMode.ShouldBe(mode);
        settings.MainWindowBounds.ShouldBe(bounds);
    }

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
    public void ShowWorldBorder_DefaultsToFalse_WhenSettingIsMissing()
    {
        var settings = JsonSerializer.Deserialize<UserSettings>("{}");
        settings.ShouldNotBeNull();
        settings.ShowWorldBorder.ShouldBeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WorldBorderVisibilitySurvivesSerialization(bool visible)
    {
        var json = JsonSerializer.Serialize(new UserSettings { ShowWorldBorder = visible });
        var settings = JsonSerializer.Deserialize<UserSettings>(json);
        settings.ShouldNotBeNull();
        settings.ShowWorldBorder.ShouldBe(visible);
    }

    [Fact]
    public async Task WorldBorderVisibility_PersistsEditorChangesOnly()
    {
        await ProductionExecutionTests.Ui.Value.InvokeAsync(() =>
        {
            var settings = UserSettingsService.Current;
            var savedVisibility = settings.ShowWorldBorder;
            var vm = new WorldViewModel();
            try
            {
                vm.ShowWorldBorder.ShouldBe(savedVisibility);
                string? changedProperty = null;
                vm.PropertyChanged += (_, e) => changedProperty = e.PropertyName;

                vm.SetWorldBorderVisibility(!savedVisibility, persist: false);
                vm.ShowWorldBorder.ShouldBe(!savedVisibility);
                changedProperty.ShouldBe(nameof(WorldViewModel.ShowWorldBorder));
                settings.ShowWorldBorder.ShouldBe(savedVisibility);

                vm.ShowWorldBorder = !savedVisibility;
                settings.ShowWorldBorder.ShouldBe(!savedVisibility);
            }
            finally
            {
                settings.ShowWorldBorder = savedVisibility;
            }
        });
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
