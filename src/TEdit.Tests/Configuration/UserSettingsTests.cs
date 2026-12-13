using System.Text.Json;
using System.Text.Json.Serialization;
using Shouldly;
using TEdit.Configuration;
using TEdit.Tests.Scripting;
using TEdit.ViewModel;

namespace TEdit.Tests.Configuration;

[NotInParallel]
public class UserSettingsTests
{
    [Test]
    public void SidebarPanels_DefaultToVisibleForExistingSettings()
    {
        var settings = JsonSerializer.Deserialize<UserSettings>("{}");

        settings.ShouldNotBeNull();
        Enum.GetValues<SidebarTab>().ShouldAllBe(panel => settings.IsSidebarPanelVisible(panel));
    }

    [Test]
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

    [Test]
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

    [Test]
    public void WindowPlacement_DefaultsToRemembering_WhenSettingsAreMissing()
    {
        var settings = JsonSerializer.Deserialize<UserSettings>("{}");

        settings.ShouldNotBeNull();
        settings.WindowLaunchMode.ShouldBe(WindowLaunchMode.RememberLastPosition);
        settings.MainWindowBounds.ShouldBeNull();
    }

    [Test]
    [Arguments(WindowLaunchMode.Default, false)]
    [Arguments(WindowLaunchMode.CenterScreen, false)]
    [Arguments(WindowLaunchMode.Maximized, true)]
    [Arguments(WindowLaunchMode.RememberLastPosition, true)]
    public void WindowPlacementAndLaunchModeSurviveSerialization(WindowLaunchMode mode, bool maximized)
    {
        var bounds = new WindowBounds(-1425, 175, 1200, 800, IsMaximized: maximized);
        var json = JsonSerializer.Serialize(new UserSettings { WindowLaunchMode = mode, MainWindowBounds = bounds });

        var settings = JsonSerializer.Deserialize<UserSettings>(json);

        settings.ShouldNotBeNull();
        settings.WindowLaunchMode.ShouldBe(mode);
        settings.MainWindowBounds.ShouldBe(bounds);
    }

    [Test]
    public void ShowTextures_DefaultsToTrueForExistingSettings()
    {
        var settings = JsonSerializer.Deserialize<UserSettings>("{}");

        settings.ShouldNotBeNull();
        settings.ShowTextures.ShouldBeTrue();
    }

    [Test]
    public void TextureSettingsSurviveSerialization()
    {
        var json = JsonSerializer.Serialize(new UserSettings { ShowTextures = false, TextureVisibilityZoomLevel = 9f });
        var settings = JsonSerializer.Deserialize<UserSettings>(json);

        settings.ShouldNotBeNull();
        settings.ShowTextures.ShouldBeFalse();
        settings.TextureVisibilityZoomLevel.ShouldBe(9f);
    }

    [Test]
    public void ShowWorldBorder_DefaultsToFalse_WhenSettingIsMissing()
    {
        var settings = JsonSerializer.Deserialize<UserSettings>("{}");
        settings.ShouldNotBeNull();
        settings.ShowWorldBorder.ShouldBeFalse();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public void WorldBorderVisibilitySurvivesSerialization(bool visible)
    {
        var json = JsonSerializer.Serialize(new UserSettings { ShowWorldBorder = visible });
        var settings = JsonSerializer.Deserialize<UserSettings>(json);
        settings.ShouldNotBeNull();
        settings.ShowWorldBorder.ShouldBe(visible);
    }

    [Test]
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

    [Test]
    public void ShowSplashScreen_DefaultsToTrue_WhenSettingIsMissing()
    {
        var settings = JsonSerializer.Deserialize<UserSettings>("{}");

        settings.ShouldNotBeNull();
        settings.ShowSplashScreen.ShouldBeTrue();
    }

    [Test]
    public void ShowSplashScreen_CanBeDisabledAndSerialized()
    {
        var json = JsonSerializer.Serialize(new UserSettings { ShowSplashScreen = false });
        var settings = JsonSerializer.Deserialize<UserSettings>(json);

        settings.ShouldNotBeNull();
        settings.ShowSplashScreen.ShouldBeFalse();
    }

    [Test]
    public void GridSettings_DefaultToOneTileGridAtOrigin_WhenMissing()
    {
        var settings = JsonSerializer.Deserialize<UserSettings>("{}");

        settings.ShouldNotBeNull();
        settings.GridSpacingX.ShouldBe(1);
        settings.GridSpacingY.ShouldBe(1);
        settings.GridOffsetX.ShouldBe(0);
        settings.GridOffsetY.ShouldBe(0);
    }

    [Test]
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

    [Test]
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
