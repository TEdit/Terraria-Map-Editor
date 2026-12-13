using System;
using System.Linq;
using TEdit.Editor;
#if !TEDIT_AVALONIA
using TEdit.Editor.Tools;
#endif
using TEdit.Geometry;
using TEdit.Terraria;

namespace TEdit.Configuration;

public sealed record PaintToolPreferences
{
    public BrushPreferences? Brush { get; init; }
    public PaintModePreferences? Paint { get; init; }
    public WireRoutingPreferences? PencilRouting { get; init; }
    public WireRoutingPreferences? BrushRouting { get; init; }

#if !TEDIT_AVALONIA
    internal void RestoreWireRouting(PencilTool pencil, BrushTool brushTool)
    {
        if (PencilRouting is { } pencilRouting)
            pencil.SetWireState(pencilRouting.Enabled, pencilRouting.ValidMode, pencilRouting.VerticalFirst);
        if (BrushRouting is { } brushRouting)
            brushTool.SetWireState(brushRouting.Enabled, brushRouting.ValidMode, brushRouting.VerticalFirst);
    }

#endif
    internal static T ValidEnum<T>(T value, T fallback) where T : struct, Enum =>
        Enum.IsDefined(value) ? value : fallback;
}

public sealed record WireRoutingPreferences(bool Enabled, WireRoutingMode Mode, bool? VerticalFirst)
{
    internal WireRoutingMode ValidMode => PaintToolPreferences.ValidEnum(Mode, WireRoutingMode.Elbow90);
}

public sealed record BrushPreferences
{
    public int Width { get; init; } = ToolDefaultData.BrushWidth;
    public int Height { get; init; } = ToolDefaultData.BrushHeight;
    public bool IsLocked { get; init; } = ToolDefaultData.BrushWidth == ToolDefaultData.BrushHeight;
    public int Outline { get; init; } = ToolDefaultData.BrushOutline;
    public bool IsOutline { get; init; }
    public BrushShape Shape { get; init; } = ToolDefaultData.BrushShape;
    public double Rotation { get; init; } = ToolDefaultData.BrushRotation;
    public bool FlipHorizontal { get; init; } = ToolDefaultData.BrushFlipHorizontal;
    public bool FlipVertical { get; init; } = ToolDefaultData.BrushFlipVertical;
    public bool IsSpray { get; init; } = ToolDefaultData.BrushIsSpray;
    public int SprayDensity { get; init; } = ToolDefaultData.BrushSprayDensity;
    public int SprayTickMs { get; init; } = ToolDefaultData.BrushSprayTickMs;

    internal static BrushPreferences Capture(BrushSettings brush) => new()
    {
        Width = brush.Width,
        Height = brush.Height,
        IsLocked = brush.IsLocked,
        Outline = brush.Outline,
        IsOutline = brush.IsOutline,
        Shape = brush.Shape,
        Rotation = double.IsFinite(brush.Rotation) ? brush.Rotation : 0,
        FlipHorizontal = brush.FlipHorizontal,
        FlipVertical = brush.FlipVertical,
        IsSpray = brush.IsSpray,
        SprayDensity = brush.SprayDensity,
        SprayTickMs = brush.SprayTickMs
    };

    internal void Restore(BrushSettings brush)
    {
        // Turning on the size lock doesn't resize the brush. Restore each dimension independently.
        brush.IsLocked = false;
        brush.Width = Width;
        brush.Height = Height;
        brush.IsLocked = IsLocked;
        brush.Outline = Outline;
        brush.IsOutline = IsOutline;
        brush.Shape = PaintToolPreferences.ValidEnum(Shape, brush.Shape);
        brush.Rotation = double.IsFinite(Rotation) ? Math.Clamp(Rotation, 0, 360) : brush.Rotation;
        brush.FlipHorizontal = FlipHorizontal;
        brush.FlipVertical = FlipVertical;
        brush.IsSpray = IsSpray;
        brush.SprayDensity = SprayDensity;
        brush.SprayTickMs = SprayTickMs;
    }
}

public sealed record PaintModePreferences
{
    public PaintMode PaintMode { get; init; } = ToolDefaultData.PaintMode;
    public bool IsEraser { get; init; }
    public int Tile { get; init; } = ToolDefaultData.PaintTile;
    public int Wall { get; init; } = ToolDefaultData.PaintWall;
    public bool TileStyleActive { get; init; } = ToolDefaultData.PaintTileActive;
    public bool WallStyleActive { get; init; } = ToolDefaultData.PaintWallActive;
    public PaintMaskPreferences? TileMask { get; init; }
    public PaintMaskPreferences? WallMask { get; init; }
    public LiquidType LiquidType { get; init; }
    public LiquidAmountMode LiquidAmountMode { get; init; } = LiquidAmountMode.OneHundredPercent;
    public bool ExtrasActive { get; init; }
    public bool BrickStyleActive { get; init; }
    public BrickStyle BrickStyle { get; init; } = BrickStyle.Full;
    public bool Actuator { get; init; }
    public bool ActuatorInActive { get; init; }
    public bool TilePaintActive { get; init; }
    public bool WallPaintActive { get; init; }
    public int TileColor { get; init; }
    public int WallColor { get; init; }
    public bool EnableTileCoating { get; init; }
    public bool EnableWallCoating { get; init; }
    public bool TileCoatingIlluminant { get; init; }
    public bool TileCoatingEcho { get; init; }
    public bool WallCoatingIlluminant { get; init; }
    public bool WallCoatingEcho { get; init; }
    public bool RedWireActive { get; init; } = ToolDefaultData.RedWire;
    public bool BlueWireActive { get; init; } = ToolDefaultData.BlueWire;
    public bool GreenWireActive { get; init; } = ToolDefaultData.GreenWire;
    public bool YellowWireActive { get; init; } = ToolDefaultData.YellowWire;
    public JunctionBoxMode JunctionBoxMode { get; init; } = JunctionBoxMode.None;
    public bool WireReplaceRed { get; init; }
    public bool WireReplaceBlue { get; init; }
    public bool WireReplaceGreen { get; init; }
    public bool WireReplaceYellow { get; init; }
    public WireReplaceMode WireReplaceModeRed { get; init; } = WireReplaceMode.Red;
    public WireReplaceMode WireReplaceModeBlue { get; init; } = WireReplaceMode.Blue;
    public WireReplaceMode WireReplaceModeGreen { get; init; } = WireReplaceMode.Green;
    public WireReplaceMode WireReplaceModeYellow { get; init; } = WireReplaceMode.Yellow;
    public TrackMode TrackMode { get; init; } = TrackMode.Track;
    public bool TrackSmoothEnabled { get; init; } = true;
    public int TrackTunnelHeight { get; init; } = 4;
    public int PlatformStyle { get; init; }

    internal static PaintModePreferences Capture(TilePicker picker, TileMaskSettings masks)
    {
        // Saving only tile and wall filters would change any match that uses advanced criteria.
        bool captureMasks = masks.MaskPreset != MaskPreset.ExactMatch && !masks.HasAdvancedMasks;
        return new()
        {
            PaintMode = picker.PaintMode,
            IsEraser = picker.IsEraser,
            Tile = picker.Tile,
            Wall = picker.Wall,
            TileStyleActive = picker.TileStyleActive,
            WallStyleActive = picker.WallStyleActive,
            TileMask = captureMasks ? new(masks.TileMaskMode, masks.TileMaskValue) : null,
            WallMask = captureMasks ? new(masks.WallMaskMode, masks.WallMaskValue) : null,
            LiquidType = picker.LiquidType,
            LiquidAmountMode = picker.LiquidAmountMode,
            ExtrasActive = picker.ExtrasActive,
            BrickStyleActive = picker.BrickStyleActive,
            BrickStyle = picker.BrickStyle,
            Actuator = picker.Actuator,
            ActuatorInActive = picker.ActuatorInActive,
            TilePaintActive = picker.TilePaintActive,
            WallPaintActive = picker.WallPaintActive,
            TileColor = picker.TileColor,
            WallColor = picker.WallColor,
            EnableTileCoating = picker.EnableTileCoating,
            EnableWallCoating = picker.EnableWallCoating,
            TileCoatingIlluminant = picker.TileCoatingIlluminant,
            TileCoatingEcho = picker.TileCoatingEcho,
            WallCoatingIlluminant = picker.WallCoatingIlluminant,
            WallCoatingEcho = picker.WallCoatingEcho,
            RedWireActive = picker.RedWireActive,
            BlueWireActive = picker.BlueWireActive,
            GreenWireActive = picker.GreenWireActive,
            YellowWireActive = picker.YellowWireActive,
            JunctionBoxMode = picker.JunctionBoxMode,
            WireReplaceRed = picker.WireReplaceRed,
            WireReplaceBlue = picker.WireReplaceBlue,
            WireReplaceGreen = picker.WireReplaceGreen,
            WireReplaceYellow = picker.WireReplaceYellow,
            WireReplaceModeRed = picker.WireReplaceModeRed,
            WireReplaceModeBlue = picker.WireReplaceModeBlue,
            WireReplaceModeGreen = picker.WireReplaceModeGreen,
            WireReplaceModeYellow = picker.WireReplaceModeYellow,
            TrackMode = picker.TrackMode,
            TrackSmoothEnabled = picker.TrackSmoothEnabled,
            TrackTunnelHeight = picker.TrackTunnelHeight,
            PlatformStyle = picker.PlatformStyle
        };
    }

    internal void Restore(TilePicker picker, TileMaskSettings masks)
    {
        picker.PaintMode = PaintToolPreferences.ValidEnum(PaintMode, picker.PaintMode);
        picker.IsEraser = IsEraser;
        if (WorldConfiguration.TileBricks.Any(tile => tile.Id == Tile))
            picker.Tile = Tile;
        if (WorldConfiguration.WallProperties.Any(wall => wall.Id == Wall))
            picker.Wall = Wall;
        picker.TileStyleActive = TileStyleActive;
        picker.WallStyleActive = WallStyleActive;
        RestoreMasks(masks);
        picker.LiquidType = PaintToolPreferences.ValidEnum(LiquidType, picker.LiquidType);
        picker.LiquidAmountMode = PaintToolPreferences.ValidEnum(LiquidAmountMode, picker.LiquidAmountMode);
        picker.ExtrasActive = ExtrasActive;
        picker.BrickStyleActive = BrickStyleActive;
        picker.BrickStyle = PaintToolPreferences.ValidEnum(BrickStyle, picker.BrickStyle);
        picker.Actuator = Actuator;
        picker.ActuatorInActive = ActuatorInActive;
        picker.TilePaintActive = TilePaintActive;
        picker.WallPaintActive = WallPaintActive;
        if (WorldConfiguration.PaintProperties.Any(paint => paint.Id == TileColor))
            picker.TileColor = TileColor;
        if (WorldConfiguration.PaintProperties.Any(paint => paint.Id == WallColor))
            picker.WallColor = WallColor;
        picker.EnableTileCoating = EnableTileCoating;
        picker.EnableWallCoating = EnableWallCoating;
        picker.TileCoatingIlluminant = TileCoatingIlluminant;
        picker.TileCoatingEcho = TileCoatingEcho;
        picker.WallCoatingIlluminant = WallCoatingIlluminant;
        picker.WallCoatingEcho = WallCoatingEcho;
        picker.RedWireActive = RedWireActive;
        picker.BlueWireActive = BlueWireActive;
        picker.GreenWireActive = GreenWireActive;
        picker.YellowWireActive = YellowWireActive;
        picker.JunctionBoxMode = PaintToolPreferences.ValidEnum(JunctionBoxMode, picker.JunctionBoxMode);
        picker.WireReplaceRed = WireReplaceRed;
        picker.WireReplaceBlue = WireReplaceBlue;
        picker.WireReplaceGreen = WireReplaceGreen;
        picker.WireReplaceYellow = WireReplaceYellow;
        picker.WireReplaceModeRed = PaintToolPreferences.ValidEnum(WireReplaceModeRed, picker.WireReplaceModeRed);
        picker.WireReplaceModeBlue = PaintToolPreferences.ValidEnum(WireReplaceModeBlue, picker.WireReplaceModeBlue);
        picker.WireReplaceModeGreen = PaintToolPreferences.ValidEnum(WireReplaceModeGreen, picker.WireReplaceModeGreen);
        picker.WireReplaceModeYellow = PaintToolPreferences.ValidEnum(WireReplaceModeYellow, picker.WireReplaceModeYellow);
        picker.TrackMode = PaintToolPreferences.ValidEnum(TrackMode, picker.TrackMode);
        picker.TrackSmoothEnabled = TrackSmoothEnabled;
        picker.TrackTunnelHeight = Math.Clamp(TrackTunnelHeight, 1, 10);
        if (WorldConfiguration.PlatformProperties.Any(platform => platform.Id == PlatformStyle))
            picker.PlatformStyle = PlatformStyle;
    }

    private void RestoreMasks(TileMaskSettings masks)
    {
        if (TileMask is { } tileMask)
        {
            bool hasTile = WorldConfiguration.TileBricksMask.Any(tile => tile.Id == tileMask.Value);
            if (hasTile)
                masks.TileMaskValue = tileMask.Value;
            masks.TileMaskMode = tileMask.ValidMode(hasTile);
        }
        if (WallMask is { } wallMask)
        {
            bool hasWall = WorldConfiguration.WallPropertiesMask.Any(wall => wall.Id == wallMask.Value);
            if (hasWall)
                masks.WallMaskValue = wallMask.Value;
            masks.WallMaskMode = wallMask.ValidMode(hasWall);
        }

        if (masks.TileMaskMode != MaskMode.Off || masks.WallMaskMode != MaskMode.Off)
            masks.MaskPreset = MaskPreset.Custom;
    }
}

public sealed record PaintMaskPreferences(MaskMode Mode, int Value)
{
    internal MaskMode ValidMode(bool hasId)
    {
        if (!hasId && Mode is MaskMode.Match or MaskMode.NotMatching)
            return MaskMode.Off;

        return PaintToolPreferences.ValidEnum(Mode, MaskMode.Off);
    }
}
