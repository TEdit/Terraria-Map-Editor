using System.Collections.Generic;
using System.Linq;
using TEdit.Geometry;
using TEdit.Terraria;
using TEdit.Terraria.Objects;

namespace TEdit.Editor.Interaction;

public interface ISpriteCatalog
{
    IReadOnlyList<SpriteSheet> AllSheets { get; }
    SpriteItem? SelectedStyle { get; }
    void Pick(SpriteItem style);
    TileProperty? Tile(ushort id) => WorldConfiguration.GetTileProperties(id);
}

public sealed class SpriteCatalog(World world) : ISpriteCatalog
{
    public IReadOnlyList<SpriteSheet> AllSheets { get; } = Tiles(world)
        .Where(t => t.IsFramed && t.Id is >= 0 and <= ushort.MaxValue &&
            (t.Id >= WorldConfiguration.TileCount || t.Frames is { Count: > 0 }))
        .Select(CreateSheet).ToArray();
    public SpriteItem? SelectedStyle { get; private set; }
    public void Pick(SpriteItem style) => SelectedStyle = style;

    public static IEnumerable<TileProperty> Tiles(World world) =>
        WorldConfiguration.TileProperties.Where(t =>
        t.Id < WorldConfiguration.TileCount || world.TwldData?.VirtualTileIdToMapIndex.ContainsKey((ushort)t.Id) == true);

    public static SpriteSheet CreateSheet(TileProperty tile)
    {
        var size = tile.FrameSize is { Length: > 0 } ? tile.FrameSize : [new Vector2Short(1, 1)];
        var sheet = new SpriteSheet
        {
            Tile = (ushort)tile.Id, Name = tile.Name, LocalizedName = tile.LocalizedName,
            SizeTiles = size, SizePixelsRender = tile.TextureGrid, SizePixelsInterval = tile.TextureGrid + tile.FrameGap,
            IsAnimated = tile.IsAnimated
        };
        var frames = tile.Frames is { Count: > 0 } ? tile.Frames : [new FrameProperty { Name = tile.Name }];
        foreach (var frame in frames)
        {
            var style = new SpriteItem
            {
                Tile = sheet.Tile, Style = sheet.Styles.Count, Name = frame.ToString(),
                LocalizedName = WorldConfiguration.GetLocalizedFrameName(tile, frame), UV = frame.UV,
                SizeTiles = frame.Size.X > 0 && frame.Size.Y > 0 ? frame.Size : size[0],
                SizePixelsInterval = sheet.SizePixelsInterval, Anchor = frame.Anchor,
                StyleColor = frame.Color.A > 0 ? frame.Color : tile.Color
            };
            SpritePreviewConfiguration.Configure(style, tile, frame);
            sheet.Styles.Add(style);
        }
        return sheet;
    }
}
