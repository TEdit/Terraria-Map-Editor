using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.Json.Serialization;
using TEdit.Configuration;
using TEdit.Editor;
using TEdit.Properties;
using TEdit.Terraria;
using ReactiveUI;
using TEdit5.Views.Tools;

namespace TEdit5.ViewModels;

// A virtual ID can belong to a different material after switching worlds.
public sealed record MaterialIdentity(string? Tile, string? Wall)
{
    internal static MaterialIdentity Capture(World? world, int tile, int wall)
    {
        var data = world?.TwldData;
        string? tileName = null, wallName = null;
        if (tile >= WorldConfiguration.TileCount && tile <= ushort.MaxValue &&
            data?.VirtualTileIdToMapIndex.TryGetValue((ushort)tile, out int t) == true && (uint)t < data.TileMap.Count)
            tileName = data.TileMap[t].FullName;
        if (wall >= WorldConfiguration.WallCount && wall <= ushort.MaxValue &&
            data?.VirtualWallIdToMapIndex.TryGetValue((ushort)wall, out int w) == true && (uint)w < data.WallMap.Count)
            wallName = data.WallMap[w].FullName;
        return new(tileName, wallName);
    }

    internal bool Matches(World? world, int tile, int wall) =>
        tile >= -1 && wall >= 0 &&
        (tile < WorldConfiguration.TileCount || Tile != null) &&
        (wall < WorldConfiguration.WallCount || Wall != null) &&
        this == Capture(world, tile, wall);
}

public sealed record BrushPreset(BrushPreferences Tip, PaintModePreferences Paint, MaterialIdentity Materials)
{
    internal static BrushPreset Capture(ToolSelectionViewModel tools)
    {
        var paint = PaintModePreferences.Capture(tools.TilePicker, tools.MaskSettings) with { TileMask = null, WallMask = null };
        // Inactive targets must not tie a preset to a different world's virtual IDs.
        bool material = paint.PaintMode == PaintMode.TileAndWall;
        paint = paint with
        {
            Tile = material && paint.TileStyleActive ? paint.Tile : 0,
            Wall = material && paint.WallStyleActive ? paint.Wall : 0,
            TileColor = material && paint.TilePaintActive ? paint.TileColor : 0,
            WallColor = material && paint.WallPaintActive ? paint.WallColor : 0
        };
        return new(BrushPreferences.Capture(tools.Brush), paint,
            MaterialIdentity.Capture(tools.Document?.World, paint.Tile, paint.Wall));
    }

    internal bool Available(World? world) => Paint != null && Tip != null && Materials != null &&
        Paint.PaintMode is PaintMode.TileAndWall or PaintMode.Wire or PaintMode.Liquid &&
        Materials.Matches(world, Paint.Tile, Paint.Wall) &&
        WorldConfiguration.TileBricks.Any(t => t.Id == Paint.Tile) &&
        WorldConfiguration.WallProperties.Any(w => w.Id == Paint.Wall) &&
        WorldConfiguration.PaintProperties.Any(p => p.Id == Paint.TileColor) &&
        WorldConfiguration.PaintProperties.Any(p => p.Id == Paint.WallColor);

    internal void Restore(ToolSelectionViewModel tools)
    {
        Tip.Restore(tools.Brush);
        var picker = tools.TilePicker;
        bool material = Paint.PaintMode == PaintMode.TileAndWall;
        var paint = Paint with
        {
            Tile = material && Paint.TileStyleActive ? Paint.Tile : picker.Tile,
            Wall = material && Paint.WallStyleActive ? Paint.Wall : picker.Wall,
            TileColor = material && Paint.TilePaintActive ? Paint.TileColor : picker.TileColor,
            WallColor = material && Paint.WallPaintActive ? Paint.WallColor : picker.WallColor
        };
        paint.Restore(picker, new TileMaskSettings());
    }

    internal TilePicker CreatePicker()
    {
        var picker = new TilePicker();
        Paint.Restore(picker, new TileMaskSettings());
        return picker;
    }

    [JsonIgnore]
    public string Description
    {
        get
        {
            string name = ToolOptions.Label(Paint.PaintMode);
            if (Paint.PaintMode == PaintMode.TileAndWall)
            {
                var tile = Paint.TileStyleActive ? Materials.Tile ?? WorldConfiguration.TileBricks.FirstOrDefault(t => t.Id == Paint.Tile)?.LocalizedName : null;
                var wall = Paint.WallStyleActive ? Materials.Wall ?? WorldConfiguration.WallProperties.FirstOrDefault(w => w.Id == Paint.Wall)?.LocalizedName : null;
                if (tile != null || wall != null) name = string.Join(" + ", new[] { tile, wall }.Where(n => n != null));
            }
            if (Paint.IsEraser) name = $"{Language.tool_paint_eraser_tooltip} · {name}";
            return $"{name} · {ToolOptions.Label(Tip.Shape)} {Tip.Width} × {Tip.Height}";
        }
    }
}

public sealed record MaskSnapshot
{
    public MaterialIdentity Materials { get; init; } = new(null, null);
    public MaskPreset MaskPreset { get; init; }
    public MaskMode TileMaskMode { get; init; }
    public int TileMaskValue { get; init; }
    public MaskMode WallMaskMode { get; init; }
    public int WallMaskValue { get; init; }
    public MaskMode BrickStyleMaskMode { get; init; }
    public BrickStyle BrickStyleMaskValue { get; init; }
    public MaskMode ActuatorMaskMode { get; init; }
    public MaskMode ActuatorInActiveMaskMode { get; init; }
    public MaskMode TilePaintMaskMode { get; init; }
    public int TilePaintMaskValue { get; init; }
    public MaskMode WallPaintMaskMode { get; init; }
    public int WallPaintMaskValue { get; init; }
    public MaskMode TileEchoMaskMode { get; init; }
    public MaskMode TileIlluminantMaskMode { get; init; }
    public MaskMode WallEchoMaskMode { get; init; }
    public MaskMode WallIlluminantMaskMode { get; init; }
    public MaskMode WireRedMaskMode { get; init; }
    public MaskMode WireBlueMaskMode { get; init; }
    public MaskMode WireGreenMaskMode { get; init; }
    public MaskMode WireYellowMaskMode { get; init; }
    public MaskMode LiquidTypeMaskMode { get; init; }
    public LiquidType LiquidTypeMaskValue { get; init; }
    public LiquidLevelMaskMode LiquidLevelMaskMode { get; init; }
    public byte LiquidLevelMaskValue { get; init; }

    private static bool UsesValue(MaskMode mode) => mode is MaskMode.Match or MaskMode.NotMatching;

    internal static MaskSnapshot Capture(TileMaskSettings masks, World? world) => new()
    {
        Materials = MaterialIdentity.Capture(world, UsesValue(masks.TileMaskMode) ? masks.TileMaskValue : -1,
            UsesValue(masks.WallMaskMode) ? masks.WallMaskValue : 0),
        MaskPreset = masks.MaskPreset,
        TileMaskMode = masks.TileMaskMode,
        TileMaskValue = UsesValue(masks.TileMaskMode) ? masks.TileMaskValue : -1,
        WallMaskMode = masks.WallMaskMode,
        WallMaskValue = UsesValue(masks.WallMaskMode) ? masks.WallMaskValue : 0,
        BrickStyleMaskMode = masks.BrickStyleMaskMode,
        BrickStyleMaskValue = masks.BrickStyleMaskValue,
        ActuatorMaskMode = masks.ActuatorMaskMode,
        ActuatorInActiveMaskMode = masks.ActuatorInActiveMaskMode,
        TilePaintMaskMode = masks.TilePaintMaskMode,
        TilePaintMaskValue = UsesValue(masks.TilePaintMaskMode) ? masks.TilePaintMaskValue : 0,
        WallPaintMaskMode = masks.WallPaintMaskMode,
        WallPaintMaskValue = UsesValue(masks.WallPaintMaskMode) ? masks.WallPaintMaskValue : 0,
        TileEchoMaskMode = masks.TileEchoMaskMode,
        TileIlluminantMaskMode = masks.TileIlluminantMaskMode,
        WallEchoMaskMode = masks.WallEchoMaskMode,
        WallIlluminantMaskMode = masks.WallIlluminantMaskMode,
        WireRedMaskMode = masks.WireRedMaskMode,
        WireBlueMaskMode = masks.WireBlueMaskMode,
        WireGreenMaskMode = masks.WireGreenMaskMode,
        WireYellowMaskMode = masks.WireYellowMaskMode,
        LiquidTypeMaskMode = masks.LiquidTypeMaskMode,
        LiquidTypeMaskValue = masks.LiquidTypeMaskValue,
        LiquidLevelMaskMode = masks.LiquidLevelMaskMode,
        LiquidLevelMaskValue = masks.LiquidLevelMaskValue,
    };

    internal bool Available(World? world) => Materials != null && Materials.Matches(world, TileMaskValue, WallMaskValue) &&
        WorldConfiguration.PaintProperties.Any(p => p.Id == TilePaintMaskValue) &&
        WorldConfiguration.PaintProperties.Any(p => p.Id == WallPaintMaskValue);

    internal void Restore(TileMaskSettings masks)
    {
        using var notifications = masks.DelayChangeNotifications();
        masks.TileMaskMode = TileMaskMode;
        masks.TileMaskValue = TileMaskValue;
        masks.WallMaskMode = WallMaskMode;
        masks.WallMaskValue = WallMaskValue;
        masks.BrickStyleMaskMode = BrickStyleMaskMode;
        masks.BrickStyleMaskValue = BrickStyleMaskValue;
        masks.ActuatorMaskMode = ActuatorMaskMode;
        masks.ActuatorInActiveMaskMode = ActuatorInActiveMaskMode;
        masks.TilePaintMaskMode = TilePaintMaskMode;
        masks.TilePaintMaskValue = TilePaintMaskValue;
        masks.WallPaintMaskMode = WallPaintMaskMode;
        masks.WallPaintMaskValue = WallPaintMaskValue;
        masks.TileEchoMaskMode = TileEchoMaskMode;
        masks.TileIlluminantMaskMode = TileIlluminantMaskMode;
        masks.WallEchoMaskMode = WallEchoMaskMode;
        masks.WallIlluminantMaskMode = WallIlluminantMaskMode;
        masks.WireRedMaskMode = WireRedMaskMode;
        masks.WireBlueMaskMode = WireBlueMaskMode;
        masks.WireGreenMaskMode = WireGreenMaskMode;
        masks.WireYellowMaskMode = WireYellowMaskMode;
        masks.LiquidTypeMaskMode = LiquidTypeMaskMode;
        masks.LiquidTypeMaskValue = LiquidTypeMaskValue;
        masks.LiquidLevelMaskMode = LiquidLevelMaskMode;
        masks.LiquidLevelMaskValue = LiquidLevelMaskValue;
        masks.MaskPreset = MaskPreset;
    }
}

public sealed record PaletteEntry(string Name, BrushPreset? Brush, MaskSnapshot? Mask)
{
    [JsonIgnore] public bool HasRecentMask => Brush != null && Mask != null;
    [JsonIgnore] public bool IsSaved => Name.Length > 0;
    [JsonIgnore] public bool IsBrush => Brush != null;
    [JsonIgnore] public string Label => Name.Length > 0 ? Name : Brush?.Description ?? Language.tool_paint_mask;
}

public sealed record PalettePreferences(BrushPreset? Secondary, PaletteEntry[] Saved, PaletteEntry[] Recent);

public sealed class BrushLibrary(ToolSelectionViewModel tools) : ReactiveObject
{
    private BrushPreset? _secondary;
    public BrushPreset? Secondary
    {
        get => _secondary;
        private set
        {
            this.RaiseAndSetIfChanged(ref _secondary, value);
            Refresh();
        }
    }
    public bool CanSwap => HasSecondary && tools.ShapePaintSupported;
    public bool HasSecondary => Secondary?.Available(tools.Document?.World) == true;
    public bool CanToggleSecondary => HasSecondary || tools.Drawing.UseSecondary;
    public string SecondaryLabel => Secondary == null ? Language.common_none :
        HasSecondary ? Secondary.Description : Language.palette_unavailable;
    public ObservableCollection<PaletteEntry> Saved { get; } = [];
    public ObservableCollection<PaletteEntry> Recent { get; } = [];

    internal void Refresh()
    {
        this.RaisePropertyChanged(nameof(HasSecondary));
        this.RaisePropertyChanged(nameof(CanSwap));
        this.RaisePropertyChanged(nameof(SecondaryLabel));
        this.RaisePropertyChanged(nameof(CanToggleSecondary));
    }

    internal void Restore(PalettePreferences? preferences)
    {
        Saved.Clear();
        Recent.Clear();
        Secondary = preferences?.Secondary is { Tip: not null, Paint: not null, Materials: not null } secondary ? secondary : null;
        foreach (var entry in preferences?.Saved ?? [])
            if (Valid(entry)) Saved.Add(entry);
        foreach (var entry in (preferences?.Recent ?? []).Take(10))
            if (Valid(entry)) Recent.Add(entry);

        static bool Valid(PaletteEntry? entry) => entry is { Name: not null } &&
            (entry.Brush is { Tip: not null, Paint: not null, Materials: not null } || entry is { Brush: null, Mask: not null });
    }

    internal PalettePreferences Capture() => new(Secondary, [.. Saved], [.. Recent]);

    internal bool Save(string name, bool mask)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        var entry = mask ? new PaletteEntry(name.Trim(), null, MaskSnapshot.Capture(tools.MaskSettings, tools.Document?.World))
            : new PaletteEntry(name.Trim(), BrushPreset.Capture(tools), null);
        if (!Available(entry)) return false;
        Saved.Insert(0, entry);
        return true;
    }

    internal bool Available(PaletteEntry entry) => entry.Brush?.Available(tools.Document?.World)
        ?? entry.Mask?.Available(tools.Document?.World) == true;

    internal bool Load(PaletteEntry entry)
    {
        if (!Available(entry)) return false;
        if (entry.Brush is { } brush) brush.Restore(tools);
        else entry.Mask!.Restore(tools.MaskSettings);
        return true;
    }

    internal bool SetSecondary(BrushPreset? brush = null)
    {
        brush ??= BrushPreset.Capture(tools);
        if (!brush.Available(tools.Document?.World)) return false;
        Secondary = brush;
        return true;
    }

    internal void Swap()
    {
        var previous = Secondary;
        if (CanSwap && previous != null && SetSecondary()) previous.Restore(tools);
    }

    internal PaletteEntry Current() => new("", BrushPreset.Capture(tools),
        tools.MaskSettings.AllMasksOff ? null : MaskSnapshot.Capture(tools.MaskSettings, tools.Document?.World));

    internal void RecordEdit(PaletteEntry? stroke = null)
    {
        var entry = stroke ?? Current();
        if (!Available(entry)) return;
        Recent.Remove(entry);
        Recent.Insert(0, entry);
        if (Recent.Count > 10) Recent.RemoveAt(10);
    }
}
