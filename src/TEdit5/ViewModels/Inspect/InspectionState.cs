using TEdit.Editor.Edits;
using TEdit.Editor.Search;
using System;
using System.Linq;
using TEdit.Configuration;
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
    internal string? SpriteDataDirectory { get; set; }
    internal ObjectTarget? PendingNbtTarget { get; set; }
    internal QueryPickerViewModel FindPicker { get; }
    internal QueryPickerViewModel FilterPicker { get; }

    public InspectionState(DocumentViewModel? document = null)
    {
        FindPicker = new(false, document);
        FilterPicker = new(true, document);
    }
    private (string Choice, uint? LockedVersion) _contentVersion = (ContentVersionFilter.Latest, null);

    internal void RefreshContentVersion(uint worldVersion)
    {
        var choice = ContentVersionFilter.IsActive ? ContentVersionFilter.SelectedVersion : ContentVersionFilter.Latest;
        // A conversion can change the save version without changing the document or its lock.
        uint? lockedVersion = choice == ContentVersionFilter.MatchWorld ? worldVersion : null;
        var version = (choice, lockedVersion);
        bool versionChanged = version != _contentVersion;
        _contentVersion = version;
        FindPicker.RefreshContentVersion();
        FilterPicker.RefreshContentVersion();
        Sprites?.RefreshContentVersion();
        if (Filter is { } filter && filter.Query.ForContentVersion() is { } query && query != filter.Query)
        {
            Filter = query.HasClipboardCriteria ? filter with { Query = query } : null;
            if (Filter == null) IsFilterEnabled = false;
        }
        // Matches beyond the display limit have no stored choices to recheck.
        if ((versionChanged && Results.Total > Results.Rows.Count) || Results.Rows.Any(row => row.Choice is { IsAllowed: false }))
        {
            CurrentResult = null;
            Results = new([], 0);
        }
    }

    public SpriteBrowserViewModel GetSprites(DocumentViewModel document)
    {
        if (Sprites != null) return Sprites;
        Sprites = new(document.World, SpriteDataDirectory) { ThumbnailSize = document.Layers.SpriteThumbnailSize };
        Sprites.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Sprites.ThumbnailSize))
                document.Layers.SpriteThumbnailSize = (int)Sprites.ThumbnailSize;
            else if (e.PropertyName is nameof(Sprites.SelectedStyle) or nameof(Sprites.SelectedBiomeIndex))
                this.RaisePropertyChanged(nameof(Sprites));
        };
        document.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(document.CursorTileCoordinate))
                Sprites.UpdateBiome((int)document.CursorTileCoordinate.X, (int)document.CursorTileCoordinate.Y);
        };
        Sprites.StyleSelected += () => document.ToolSelection.SelectTool("Sprite2");
        Sprites.SheetsChanged += () =>
        {
            FindPicker.RefreshSprites();
            FilterPicker.RefreshSprites();
            if (Filter?.Query.HasSprites == true)
            {
                IsFilterEnabled = false;
                Filter = null;
            }
            if (Results.HasOverlay)
            {
                CurrentResult = null;
                Results = new([], 0);
            }
        };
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
