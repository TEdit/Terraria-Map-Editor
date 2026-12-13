using System;
using TEdit.Terraria;

namespace TEdit5.ViewModels.Inspect;

public enum FilterBackground { Normal, Transparent, Custom }

public record FilterOptions(WorldQuery Query, bool Hide, double Darken, double Desaturate,
    FilterBackground Background, uint BackgroundArgb, bool FilterClipboard);

/// <summary>Inspection data belongs to one world session, independent of the viewport implementation.</summary>
public partial class InspectionState : ReactiveObject
{
    [Reactive] private FilterOptions? _filter;
    [Reactive] private bool _isFilterEnabled;
    [Reactive] private SearchResults _results = new([], 0);
    [Reactive] private WorldMatch? _currentResult;
    [Reactive] private object? _selectedObject;
    public SpriteBrowserViewModel? Sprites { get; private set; }
    internal ObjectTarget? PendingNbtTarget { get; set; }

    public SpriteBrowserViewModel GetSprites(DocumentViewModel document)
    {
        if (Sprites != null) return Sprites;
        Sprites = new(document.World) { ThumbnailSize = document.Layers.SpriteThumbnailSize };
        Sprites.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Sprites.ThumbnailSize))
                document.Layers.SpriteThumbnailSize = (int)Sprites.ThumbnailSize;
        };
        Sprites.StyleSelected += () => document.ToolSelection.SelectTool("Sprite2");
        return Sprites;
    }

    public void OpenObject(object source)
    {
        if (source is not (Chest or Sign or TileEntity or TreeAnchor))
            throw new ArgumentException(nameof(source));
        SelectedObject = source;
    }

    public bool TrySelectAt(World world, int x, int y)
    {
        if (!world.ValidTileLocation(x, y)) return false;
        object? target = (object?)world.GetChestAtTile(x, y, true)
            ?? (object?)world.GetSignAtTile(x, y, true)
            ?? world.GetTileEntityAtTile(x, y, true);
        if (target == null && world.Tiles[x, y] is { IsActive: true, Type: (int)TileType.ChristmasTree })
        {
            var anchor = world.GetXmas(x, y);
            if (world.ValidTileLocation(anchor)) target = new TreeAnchor(anchor.X, anchor.Y);
        }
        if (target == null) return false;
        OpenObject(target);
        return true;
    }
}
