using System.Text.Json;
using System.Text.Json.Serialization;
using Shouldly;
using TEdit.Configuration;
using TEdit.Editor;
using TEdit.Geometry;
using TEdit.Terraria;
using Xunit;

namespace TEdit.Tests.Configuration;

public class PaintToolPreferencesTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public void ExistingSettingsHaveNoPaintToolOverrides()
    {
        var settings = JsonSerializer.Deserialize<UserSettings>("{}", JsonOptions);

        settings.ShouldNotBeNull();
        settings.PaintTools.ShouldBeNull();
    }

    [Fact]
    public void PaintAndBrushSettingsRestoreIntoNewTools()
    {
        var brush = new BrushSettings
        {
            IsLocked = false,
            Width = 37,
            Height = 13,
            Outline = 3,
            IsOutline = true,
            Shape = BrushShape.Star,
            Rotation = 45,
            FlipHorizontal = true,
            FlipVertical = true,
            IsSpray = true,
            SprayDensity = 42,
            SprayTickMs = 75
        };
        brush.IsLocked = true;

        var picker = new TilePicker
        {
            PaintMode = PaintMode.Sprites,
            IsEraser = false,
            Tile = 1,
            Wall = 1,
            TileStyleActive = false,
            WallStyleActive = true,
            ExtrasActive = true,
            BrickStyleActive = true,
            BrickStyle = BrickStyle.SlopeTopRight,
            Actuator = true,
            ActuatorInActive = true,
            TilePaintActive = true,
            WallPaintActive = true,
            TileColor = 1,
            WallColor = 2,
            EnableTileCoating = true,
            EnableWallCoating = true,
            TileCoatingEcho = true,
            WallCoatingIlluminant = true,
            RedWireActive = false,
            YellowWireActive = true,
            JunctionBoxMode = JunctionBoxMode.Right,
            WireReplaceRed = true,
            WireReplaceModeRed = WireReplaceMode.Blue,
            LiquidType = LiquidType.Shimmer,
            LiquidAmountMode = LiquidAmountMode.TwentyPercent,
            TrackMode = TrackMode.Booster,
            TrackSmoothEnabled = false,
            TrackTunnelHeight = 7,
            PlatformStyle = WorldConfiguration.PlatformProperties.First(style => style.Id > 0).Id,
            PlatformStairDirection = -1
        };

        var masks = new TileMaskSettings
        {
            TileMaskMode = MaskMode.Match,
            TileMaskValue = -1,
            WallMaskMode = MaskMode.NotMatching,
            WallMaskValue = 2
        };

        var preferences = new PaintToolPreferences
        {
            Brush = BrushPreferences.Capture(brush),
            Paint = PaintModePreferences.Capture(picker, masks),
            PencilRouting = new(true, WireRoutingMode.Miter45, false),
            BrushRouting = new(false, WireRoutingMode.Elbow90, true)
        };
        var json = JsonSerializer.Serialize(new UserSettings { PaintTools = preferences, TrackTunnelEnabled = false }, JsonOptions);
        var restored = JsonSerializer.Deserialize<UserSettings>(json, JsonOptions)!;
        restored.PaintTools.ShouldBe(preferences);
        restored.TrackTunnelEnabled.ShouldBeFalse();

        var restoredBrush = new BrushSettings();
        var restoredPicker = new TilePicker();
        var restoredMasks = new TileMaskSettings();
        restored.PaintTools!.Brush!.Restore(restoredBrush);
        restored.PaintTools.Paint!.Restore(restoredPicker, restoredMasks);

        BrushPreferences.Capture(restoredBrush).ShouldBe(preferences.Brush);
        restoredBrush.CachedInteriorOffsets.ShouldBe(brush.CachedInteriorOffsets);
        PaintModePreferences.Capture(restoredPicker, restoredMasks).ShouldBe(preferences.Paint);
        restoredMasks.MaskPreset.ShouldBe(MaskPreset.Custom);
        restoredPicker.PlatformStairDirection.ShouldBe(0);
    }

    [Fact]
    public void InvalidSavedValuesKeepUsableDefaults()
    {
        var brush = new BrushSettings();
        var picker = new TilePicker();
        var masks = new TileMaskSettings();
        var defaultShape = brush.Shape;
        var defaults = PaintModePreferences.Capture(picker, masks);

        new BrushPreferences
        {
            Width = int.MaxValue,
            Height = 0,
            Shape = (BrushShape)999,
            Rotation = double.PositiveInfinity,
            SprayDensity = 999,
            SprayTickMs = 0
        }.Restore(brush);
        new PaintModePreferences
        {
            PaintMode = (PaintMode)999,
            Tile = 21, // A chest is a framed tile and therefore cannot be painted as a block.
            Wall = 100_000,
            TileColor = 256,
            WallColor = -1,
            PlatformStyle = -5,
            TrackTunnelHeight = -1,
            TileMask = new(MaskMode.NotMatching, 100_000),
            WallMask = new(MaskMode.Empty, 100_000)
        }.Restore(picker, masks);

        brush.Width.ShouldBe(brush.MaxWidth);
        brush.Height.ShouldBe(brush.MinHeight);
        brush.Shape.ShouldBe(defaultShape);
        brush.Rotation.ShouldBe(0d);
        brush.SprayDensity.ShouldBe(100);
        brush.SprayTickMs.ShouldBe(10);
        picker.PaintMode.ShouldBe(defaults.PaintMode);
        picker.Tile.ShouldBe(defaults.Tile);
        picker.Wall.ShouldBe(defaults.Wall);
        picker.TileColor.ShouldBe(defaults.TileColor);
        picker.WallColor.ShouldBe(defaults.WallColor);
        picker.PlatformStyle.ShouldBe(defaults.PlatformStyle);
        picker.TrackTunnelHeight.ShouldBe(1);
        masks.TileMaskMode.ShouldBe(MaskMode.Off);
        masks.WallMaskMode.ShouldBe(MaskMode.Empty);
        masks.MaskPreset.ShouldBe(MaskPreset.Custom);
    }

    [Fact]
    public void InvalidTypeFiltersKeepMaskPresetOff()
    {
        var masks = new TileMaskSettings();

        new PaintModePreferences
        {
            TileMask = new(MaskMode.Match, 100_000),
            WallMask = new(MaskMode.NotMatching, 100_000)
        }.Restore(new TilePicker(), masks);

        masks.AllMasksOff.ShouldBeTrue();
        masks.MaskPreset.ShouldBe(MaskPreset.Off);
    }

    [Theory]
    [InlineData(MaskPreset.Off)]
    [InlineData(MaskPreset.Custom)]
    public void AdvancedCriteriaDoNotLeaveBehindPartialMasks(MaskPreset preset)
    {
        var masks = new TileMaskSettings
        {
            MaskPreset = preset,
            TileMaskMode = MaskMode.Match,
            TileMaskValue = 1,
            WallMaskMode = MaskMode.NotMatching,
            WallMaskValue = 2,
            WireRedMaskMode = MaskMode.Match
        };

        var preferences = PaintModePreferences.Capture(new TilePicker(), masks);

        preferences.TileMask.ShouldBeNull();
        preferences.WallMask.ShouldBeNull();
    }

    [Fact]
    public void ExactMatchSampleDoesNotLeaveBehindPartialMasks()
    {
        var masks = new TileMaskSettings();
        masks.SetFromTile(new Tile { IsActive = true, Type = 1, Wall = 2 });

        var preferences = PaintModePreferences.Capture(new TilePicker(), masks);

        preferences.TileMask.ShouldBeNull();
        preferences.WallMask.ShouldBeNull();
    }
}
