using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using TEdit.Geometry;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit.Terraria.Loaders;
using TEdit.Terraria.Objects;
using TEdit.Terraria.TModLoader;
using TEdit.ViewModel;

namespace TEdit5.ViewModels.Inspect;

/// <summary>Edits a detached draft. Only Save or Reset can publish a sheet to the owning browser.</summary>
public sealed partial class SpriteSheetEditorViewModel : ReactiveObject
{
    private TileProperty _tile;
    private readonly Func<ModTileOverride?, int, TileProperty>? _publish;
    public bool CanSave => _publish != null;
    private readonly int _initialStyle;
    private readonly Dictionary<EditableFrame, FrameProperty> _originals = [];
    private EditableFrame? _selectedFrame;
    private static readonly FrameAnchor[] AnchorValues = Enum.GetValues<FrameAnchor>();
    public string[] Anchors { get; } = AnchorValues.Select(WorldConfiguration.GetLocalizedAnchor).ToArray();
    public ObservableCollection<EditableFrame> Frames { get; } = [];
    public string TileName => _tile.LocalizedName;
    public int TileId => _tile.Id;
    public string Title => string.Format(Language.spriteeditor_title_format, TileName);

    [Reactive] private short _textureGridX;
    [Reactive] private short _textureGridY;
    [Reactive] private short _frameGapX;
    [Reactive] private short _frameGapY;
    [Reactive] private short _frameSizeX;
    [Reactive] private short _frameSizeY;
    [Reactive] private string _coordinateHeightsText = "";
    [Reactive] private bool _isAnimated;
    [Reactive] private string _status = "";

    public EditableFrame? SelectedFrame
    {
        get => _selectedFrame;
        set
        {
            this.RaiseAndSetIfChanged(ref _selectedFrame, value);
            this.RaisePropertyChanged(nameof(HasSelection));
            this.RaisePropertyChanged(nameof(AnchorIndex));
        }
    }

    public bool HasSelection => SelectedFrame != null;

    public int AnchorIndex
    {
        get => SelectedFrame == null ? -1 : Array.IndexOf(AnchorValues, SelectedFrame.Anchor);
        set
        {
            if (SelectedFrame == null || value < 0 || value >= AnchorValues.Length) return;
            SelectedFrame.Anchor = AnchorValues[value];
            this.RaisePropertyChanged();
        }
    }

    public SpriteSheetEditorViewModel(TileProperty tile, int initialStyle = 0) : this(tile, initialStyle, null, null) { }

    internal SpriteSheetEditorViewModel(TileProperty tile, int initialStyle, ModTileOverride? saved,
        Func<ModTileOverride?, int, TileProperty>? publish)
    {
        _tile = tile;
        _initialStyle = initialStyle;
        _publish = publish;
        Load();
        CoordinateHeightsText = saved?.CoordinateHeights is { } heights ? string.Join(", ", heights) : "";
        Status = saved == null ? Language.spriteeditor_status_ready : Language.spriteeditor_status_override_loaded;
    }

    public void Save()
    {
        if (_publish == null) return;
        var value = BuildCopy().Tiles[_tile.ShortName];
        if (value.Frames is not { Count: > 0 }) throw new InvalidDataException(Language.spriteeditor_frames);
        _tile = _publish(value, SelectedFrame == null ? 0 : Frames.IndexOf(SelectedFrame));
        Status = string.Format(Language.scripting_saved, _tile.LocalizedName);
    }

    public void Reset()
    {
        if (_publish != null) _tile = _publish(null, _initialStyle);
        Load();
    }

    private void Load()
    {
        var size = _tile.FrameSize is { Length: > 0 } ? _tile.FrameSize[0] : new Vector2Short(1, 1);
        TextureGridX = _tile.TextureGrid.X;
        TextureGridY = _tile.TextureGrid.Y;
        FrameGapX = _tile.FrameGap.X;
        FrameGapY = _tile.FrameGap.Y;
        FrameSizeX = size.X;
        FrameSizeY = size.Y;
        CoordinateHeightsText = "";
        IsAnimated = _tile.IsAnimated;
        SelectedFrame = null;
        Frames.Clear();
        _originals.Clear();
        foreach (var source in _tile.Frames ?? [])
        {
            var frame = EditableFrame.FromFrameProperty(source, _tile, _tile.TextureGrid, _tile.FrameGap, size);
            _originals.Add(frame, source);
            Frames.Add(frame);
        }
        if (Frames.Count != 0) SelectedFrame = Frames[Math.Clamp(_initialStyle, 0, Frames.Count - 1)];
        Status = Language.spriteeditor_status_reset_default;
    }

    public void Add()
    {
        var frame = new EditableFrame { Name = _tile.ShortName, SizeX = FrameSizeX, SizeY = FrameSizeY };
        Frames.Add(frame);
        SelectedFrame = frame;
        Status = "";
    }

    internal EditableFrame Selection(int x1, int y1, int x2, int y2, int width, int height)
    {
        int dx = TextureGridX + FrameGapX, dy = TextureGridY + FrameGapY;
        if (dx <= 0 || dy <= 0 || width <= 0 || height <= 0)
            throw new InvalidDataException(Language.spriteeditor_grid_settings);
        int Col(int x) => Math.Clamp(x, 0, width - 1) / dx;
        int Row(int y) => Math.Clamp(y, 0, height - 1) / dy;
        int x = Col(Math.Min(x1, x2)) * dx, y = Row(Math.Min(y1, y2)) * dy;
        int cols = Math.Abs(Col(x1) - Col(x2)) + 1, rows = Math.Abs(Row(y1) - Row(y2)) + 1;
        var uv = TileProperty.GetWorldUV((ushort)TileId, (ushort)x, (ushort)y);
        return new EditableFrame
        {
            Name = _tile.ShortName, UvX = uv.X, UvY = uv.Y,
            SizeX = (short)cols, SizeY = (short)rows, PixelX = x, PixelY = y,
            PixelWidth = cols * dx - FrameGapX, PixelHeight = rows * dy - FrameGapY
        };
    }

    public void Remove(EditableFrame frame)
    {
        int index = Frames.IndexOf(frame);
        if (index < 0) return;
        bool active = SelectedFrame == frame;
        _originals.Remove(frame);
        Frames.RemoveAt(index);
        if (active) SelectedFrame = Frames.Count == 0 ? null : Frames[Math.Min(index, Frames.Count - 1)];
        Status = "";
    }

    private FrameProperty ExportFrame(EditableFrame frame)
    {
        var value = frame.ToFrameProperty();
        if (!_originals.TryGetValue(frame, out var source)) return value;
        value.Id = source.Id;
        value.Color = source.Color;
        value.SourceRect = source.SourceRect?.ToArray();
        value.OffsetPx = source.OffsetPx?.ToArray();
        value.BuffName = source.BuffName;
        value.BuffRadius = source.BuffRadius;
        value.BuffColor = source.BuffColor;
        return value;
    }

    internal Vector2Short TexturePosition(EditableFrame frame) =>
        TileProperty.GetRenderUV((ushort)TileId, frame.UvX, frame.UvY);

    internal (int X, int Y, int Width, int Height) BoundsOf(EditableFrame frame)
    {
        if (_originals.TryGetValue(frame, out var original) &&
            original.SourceRect is [>= 0, >= 0, > 0, > 0] rect)
            return (rect[0], rect[1], rect[2], rect[3]);
        var pos = TexturePosition(frame);
        var width = frame.SizeX * (TextureGridX + FrameGapX) - FrameGapX;
        var height = frame.SizeY * (TextureGridY + FrameGapY) - FrameGapY;
        // Allow partially entered row heights while the field has focus.
        if (frame.SizeY == FrameSizeY && ParsedHeights is { } heights && heights.Length == FrameSizeY)
            height = TmodTextureExtractor.ComputeFrameHeightFromCoordinateHeights(heights, FrameGapY);
        return (pos.X, pos.Y, Math.Max(1, width), Math.Max(1, height));
    }

    public void Regenerate(int width, int height, byte[]? rgba = null, bool single = false)
    {
        if (TextureGridX < 1 || TextureGridY < 1 || FrameGapX < 0 || FrameGapY < 0 || width < 1 || height < 1)
            throw new InvalidDataException(Language.spriteeditor_grid_settings);
        int cols = Math.Max(1, (width + FrameGapX) / (TextureGridX + FrameGapX));
        int rows = Math.Max(1, (height + FrameGapY) / (TextureGridY + FrameGapY));
        var (sizeX, sizeY) = single ? ((short)cols, (short)rows)
            : rgba == null ? (FrameSizeX, FrameSizeY)
            : TmodTextureExtractor.DetectFrameSizeFromRgba(rgba, width, height, TextureGridX, TextureGridY,
                FrameGapX, FrameGapY, cols, rows);
        var heights = ParseHeights(sizeY);
        var grid = new SpriteFrameGrid(TextureGridX, TextureGridY, FrameGapX, FrameGapY, sizeX, sizeY, IsAnimated);
        var frames = grid.Generate(width, height, heights);
        using var pending = frames.GetEnumerator();
        if (!pending.MoveNext()) throw new InvalidDataException(Language.spriteeditor_grid_settings);
        SelectedFrame = null;
        _originals.Clear();
        Frames.Clear();
        FrameSizeX = sizeX;
        FrameSizeY = sizeY;
        do
        {
            var frame = pending.Current;
            // The grid is laid out on the texture. Override files store world coordinates.
            var world = TileProperty.GetWorldUV((ushort)TileId, (ushort)frame.PixelX, (ushort)frame.PixelY);
            frame.UvX = world.X;
            frame.UvY = world.Y;
            Frames.Add(frame);
        } while (!single && pending.MoveNext());
        SelectedFrame = Frames[0];
        Status = Language.spriteeditor_status_ready;
    }

    internal ModTileOverrideFile BuildCopy()
    {
        if (TextureGridX < 1 || TextureGridY < 1 || FrameGapX < 0 || FrameGapY < 0 ||
            FrameSizeX < 1 || FrameSizeY < 1 || Frames.Any(f => f.SizeX < 1 || f.SizeY < 1))
            throw new InvalidDataException(Language.spriteeditor_grid_settings);

        var heights = ParseHeights(FrameSizeY);
        var sizes = _tile.FrameSize is { Length: > 0 } ? _tile.FrameSize.ToArray() : new Vector2Short[1];
        sizes[0] = new(FrameSizeX, FrameSizeY);
        var copy = new ModTileOverrideFile();
        copy.Tiles[_tile.ShortName] = new ModTileOverride
        {
            TextureGrid = new(TextureGridX, TextureGridY), FrameGap = new(FrameGapX, FrameGapY),
            FrameSize = sizes, CoordinateHeights = heights, IsAnimated = IsAnimated,
            TreeMode = _tile.TreeMode, Frames = Frames.Select(ExportFrame).ToList()
        };
        return copy;
    }

    // The editor can paint hundreds of outlines per pass. Parse heights once per text edit.
    private string? _parsedText;
    private short[]? _parsedHeights;
    private short[]? ParsedHeights
    {
        get
        {
            if (_parsedText == CoordinateHeightsText) return _parsedHeights;
            _parsedText = CoordinateHeightsText;
            _parsedHeights = null;
            if (string.IsNullOrWhiteSpace(_parsedText)) return null;
            var parts = _parsedText.Split(',', StringSplitOptions.TrimEntries);
            var heights = new short[parts.Length];
            for (int i = 0; i < parts.Length; i++)
                if (!short.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out heights[i]) || heights[i] < 1)
                    return null;
            return _parsedHeights = heights;
        }
    }

    private short[]? ParseHeights(short sizeY)
    {
        if (string.IsNullOrWhiteSpace(CoordinateHeightsText)) return null;
        if (ParsedHeights is not { } heights || heights.Length != sizeY)
            throw new InvalidDataException(Language.spriteeditor_row_heights_tooltip);
        return heights;
    }

    internal async Task ExportAsync(string path)
    {
        if (!string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(Language.menu_file_saveas);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(BuildCopy(), TerrariaJsonContext.Shared.ModTileOverrideFile);
        await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, true);
        await stream.WriteAsync(bytes);
    }
}
