using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using TEdit.Common.Serialization;
using TEdit.Geometry;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit.Terraria.Objects;
using TEdit.Terraria.TModLoader;
using TEdit.ViewModel;

namespace TEdit5.ViewModels.Inspect;

/// <summary>Edits a detached sheet. Export creates a standalone override without changing the active world or catalog.</summary>
public sealed partial class SpriteSheetEditorViewModel : ReactiveObject
{
    private readonly TileProperty _tile;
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

    public SpriteSheetEditorViewModel(TileProperty tile, int initialStyle = 0)
    {
        _tile = tile;
        _initialStyle = initialStyle;
        Reset();
        Status = Language.spriteeditor_status_ready;
    }

    public void Reset()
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

    private short[]? ParseHeights(short sizeY)
    {
        if (string.IsNullOrWhiteSpace(CoordinateHeightsText)) return null;
        string[] parts = CoordinateHeightsText.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length != sizeY)
            throw new InvalidDataException(Language.spriteeditor_row_heights_tooltip);
        var heights = new short[parts.Length];
        for (int i = 0; i < parts.Length; i++)
            if (!short.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out heights[i]) || heights[i] < 1)
                throw new InvalidDataException(Language.spriteeditor_row_heights_tooltip);
        return heights;
    }

    internal async Task ExportAsync(string path)
    {
        if (!string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(Language.menu_file_saveas);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(BuildCopy(), TEditJsonSerializer.DefaultOptions);
        await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, true);
        await stream.WriteAsync(bytes);
    }
}
