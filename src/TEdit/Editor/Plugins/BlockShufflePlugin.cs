using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using TEdit.Editor.Undo;
using TEdit.Geometry;
using TEdit.Render;
using TEdit.Terraria;
using TEdit.ViewModel;

namespace TEdit.Editor.Plugins;

public sealed class BlockShufflePlugin : BasePlugin //Originally: HackedPlugin, BlockShuffle
{
    public BlockShufflePlugin(WorldViewModel worldViewModel) : base(worldViewModel)
    {
        Name = "Shuffle Block Locations";
        TitleKey = "plugin_blockshuffle_title";
    }

    protected override async Task ExecuteCoreAsync()
    {
        //Check if a world is loaded
        if (_wvm.CurrentWorld == null)
            return;

        //Show settings window / get settings
        BlockShufflePluginView settingsView = new(_wvm.Selection.IsActive);
        settingsView.Owner = Application.Current.MainWindow;
        if (settingsView.ShowDialog() == false)
            return;

        //Get affected area
        var selectionArea = settingsView.OnlySelection ? _wvm.Selection.SelectionArea : new(0, 0, _wvm.CurrentWorld.Size.X, _wvm.CurrentWorld.Size.Y);

        //Randomizer with Seed
        Random rng = new(settingsView.Seed);

        if (settingsView.TilesOnly)
        {
            var options = new TileShuffleOptions(
                settingsView.ReplaceEmptyPercentage,
                settingsView.ConsiderWallEmpty,
                settingsView.ConsiderLiquidEmpty,
                settingsView.ConsiderEverything,
                settingsView.SensitivePlatform);
            var world = _wvm.CurrentWorld;
            var undo = settingsView.EnableUndo ? _wvm.UndoManager : null;
            if (!await ShuffleTilesOnlyAsync(world, selectionArea, rng, options, undo, Title)) return;
            BlendRules.ResetUVCache(_wvm, selectionArea.X, selectionArea.Y, selectionArea.Width, selectionArea.Height);
        }
        else
        {
            if (!ShuffleWholeCells(selectionArea, rng, settingsView)) return;
            if (settingsView.EnableUndo)
                _wvm.UndoManager.SaveUndo(Title);
        }

        await _wvm.UpdateRenderRegionAsync(selectionArea);
        _wvm.MinimapImage = RenderMiniMap.Render(_wvm.CurrentWorld, showBackground: Configuration.UserSettingsService.Current.MinimapBackground);
    }

    private bool ShuffleWholeCells(RectangleInt32 selectionArea, Random rng, BlockShufflePluginView settingsView)
    {
        //Select all affected tiles
        List<Tile> selectedTiles = new();
        for (int x = selectionArea.Left; x < selectionArea.Right; x++) //From left to right
            for (int y = selectionArea.Top; y < selectionArea.Bottom; y++) //From top to bottom
                if (!IsSensitiveGroup(_wvm.CurrentWorld.Tiles[x, y].Type))
                {
                    if (!settingsView.IncludeTileEntities)
                        if (WorldConfiguration.GetTileProperties(_wvm.CurrentWorld.Tiles[x, y].Type).IsFramed)
                            continue;
                    if (settingsView.SensitivePlatform)
                        if ((y - 1) > 0 && IsSensitiveGroup(_wvm.CurrentWorld.Tiles[x, y - 1].Type))
                            continue;
                    if ((EmptyCheck(_wvm.CurrentWorld.Tiles[x, y], settingsView.ConsiderWallEmpty, settingsView.ConsiderLiquidEmpty)
                        && settingsView.ReplaceEmptyPercentage != 100) || settingsView.ConsiderEverything)
                        if (settingsView.ReplaceEmptyPercentage == 0) continue;
                        else
                        {
                            if (rng.Next(0, 100) < settingsView.ReplaceEmptyPercentage)
                                selectedTiles.Add(_wvm.CurrentWorld.Tiles[x, y]);
                            else continue;
                        }
                    else selectedTiles.Add(_wvm.CurrentWorld.Tiles[x, y]);
                }
        if (selectedTiles.Count <= 1)
            return false;

        //Randomize Tiles (Simple algorithm)
        int shufflesize = selectedTiles.Count;
        while (shufflesize > 1)
        {
            int k = rng.Next(shufflesize--);
            Tile temp = selectedTiles[shufflesize];
            selectedTiles[shufflesize] = selectedTiles[k];
            selectedTiles[k] = temp;
        }

        //Randomize Selection/World
        int lstIndex = 0;
        for (int x = selectionArea.Left; x < selectionArea.Right; x++)
            for (int y = selectionArea.Top; y < selectionArea.Bottom; y++)
                if (!IsSensitiveGroup(_wvm.CurrentWorld.Tiles[x, y].Type))
                {
                    if (!settingsView.IncludeTileEntities)
                        if (WorldConfiguration.GetTileProperties(_wvm.CurrentWorld.Tiles[x, y].Type).IsFramed)
                            continue;
                    if (settingsView.SensitivePlatform)
                        if ((y - 1) > 0 && IsSensitiveGroup(_wvm.CurrentWorld.Tiles[x, y - 1].Type))
                            continue;
                    //Air Replace Options
                    if ((EmptyCheck(_wvm.CurrentWorld.Tiles[x, y], settingsView.ConsiderWallEmpty, settingsView.ConsiderLiquidEmpty)
                        && settingsView.ReplaceEmptyPercentage != 100) || settingsView.ConsiderEverything)
                        if (settingsView.ReplaceEmptyPercentage == 0) continue;
                        else if (rng.Next(0, 100) >= settingsView.ReplaceEmptyPercentage)
                            continue;
                    //Safe Block before updating it!
                    if (settingsView.EnableUndo)
                        _wvm.UndoManager.SaveTile(x, y);
                    //HACK: Edits the World-View (_wvm) directly!
                    _wvm.CurrentWorld.Tiles[x, y] = selectedTiles[lstIndex];
                    //Safety: The worldborder does NOT like visual waterfalls -> Remove all Slopes.
                    if (x <= 20 || x >= _wvm.CurrentWorld.TilesWide - 20 || y <= 20 || y >= _wvm.CurrentWorld.TilesHigh - 20)
                        _wvm.CurrentWorld.Tiles[x, y].BrickStyle = BrickStyle.Full;
                    //Use "Random" Index:
                    lstIndex++;
                    if (lstIndex >= selectedTiles.Count)
                        lstIndex = 0; //Loop back
                }

        return true;
    }

    internal readonly record struct TileShuffleOptions(
        int Percentage, bool CountWallsAsEmpty, bool CountLiquidsAsEmpty, bool ApplyChanceToAll, bool KeepSupports);

    internal static async Task<bool> ShuffleTilesOnlyAsync(
        World world, RectangleInt32 area, Random rng, TileShuffleOptions options, IUndoManager? undo, string? undoLabel = null)
    {
        var entityPositions = new HashSet<Vector2Int32>();
        foreach (var chest in world.Chests)
            entityPositions.Add(new(chest.X, chest.Y));
        foreach (var sign in world.Signs)
            entityPositions.Add(new(sign.X, sign.Y));
        foreach (var entity in world.TileEntities)
            entityPositions.Add(new(entity.PosX, entity.PosY));

        var modTiles = world.TwldData?.ModTileGrid;
        if (world.TwldData is { } modData)
        {
            foreach (var entity in modData.ModTileEntities)
                if (entity.ContainsKey("X") && entity.ContainsKey("Y"))
                    entityPositions.Add(new(entity.GetShort("X"), entity.GetShort("Y")));
        }

        // Some connected plants, including cacti and vines, have no stored frames.
        var protectedTypes = new bool[WorldConfiguration.TileCount];
        for (int type = 0; type < protectedTypes.Length; type++)
        {
            var properties = WorldConfiguration.GetTileProperties(type);
            protectedTypes[type] = !properties.IsSolid || properties.IsFramed || IsSensitiveGroup(type) ||
                                   (type < world.TileFrameImportant.Length && world.TileFrameImportant[type]);
        }

        bool IsProtected(int x, int y)
        {
            var tile = world.Tiles[x, y];
            return (tile.IsActive && (tile.Type >= protectedTypes.Length || protectedTypes[tile.Type])) ||
                   entityPositions.Contains(new(x, y)) || modTiles?.ContainsKey((x, y)) == true;
        }

        bool IsSupport(int x, int y)
        {
            // A protected sprite can hang from the ceiling or attach to the side of a block.
            return (y > 0 && IsProtected(x, y - 1)) ||
                   (y + 1 < world.TilesHigh && IsProtected(x, y + 1)) ||
                   (x > 0 && IsProtected(x - 1, y)) ||
                   (x + 1 < world.TilesWide && IsProtected(x + 1, y));
        }

        area = RectangleInt32.Intersect(area, new RectangleInt32(0, 0, world.TilesWide, world.TilesHigh));
        var positions = new List<Vector2Int32>();
        for (int x = area.Left; x < area.Right; x++)
        {
            for (int y = area.Top; y < area.Bottom; y++)
            {
                var tile = world.Tiles[x, y];
                if (IsProtected(x, y) || (options.KeepSupports && tile.IsActive && IsSupport(x, y)))
                    continue;

                if (options.Percentage < 100 &&
                    (options.ApplyChanceToAll || EmptyCheck(tile, options.CountWallsAsEmpty, options.CountLiquidsAsEmpty)) &&
                    (options.Percentage == 0 || rng.Next(100) >= options.Percentage))
                    continue;

                positions.Add(new(x, y));
            }
        }

        // Shuffle only the sampled positions. Swapping in place avoids a second copy of the world's tiles.
        bool changed = false;
        for (int i = positions.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            if (i == j) continue;

            var first = positions[i];
            var second = positions[j];
            var firstTile = world.Tiles[first.X, first.Y];
            var secondTile = world.Tiles[second.X, second.Y];
            var newFirst = firstTile;
            newFirst.CopyForegroundFrom(secondTile);
            if (newFirst == firstTile) continue;

            var newSecond = secondTile;
            newSecond.CopyForegroundFrom(firstTile);
            undo?.SaveTile(world, first);
            undo?.SaveTile(world, second);
            world.Tiles[first.X, first.Y] = newFirst;
            world.Tiles[second.X, second.Y] = newSecond;
            changed = true;
        }

        if (changed && undo != null)
            await undo.SaveUndoAsync(undoLabel);

        return changed;
    }

    private static bool EmptyCheck(Tile pTile, bool pConsiderWallEmpty, bool pConsiderLiquidEmpty)
    {
        if (pConsiderWallEmpty && pConsiderLiquidEmpty) return !pTile.IsActive;
        else if (pConsiderWallEmpty) return !pTile.IsActive && !pTile.HasLiquid;
        else if (pConsiderLiquidEmpty) return !pTile.IsActive && pTile.Wall == 0 && !pTile.HasWire;
        else return pTile.IsEmpty;
    }

    private static bool IsSensitiveGroup(int pTileType)
    {
        if (  TileTypes.IsChest(pTileType)
           || TileTypes.IsSign(pTileType)
           || TileTypes.IsTileEntity(pTileType)
           || IsSensitive(pTileType)
            ) return true;
        else return false;
    }
    private static bool IsSensitive(int pTileType)
    {
        return pTileType == 12 //Heart Crystal
            || pTileType == 26 //Demon Altar
            || pTileType == 31 //Orb/Heart
            || pTileType == 231 //Larva
            || pTileType == 237 //Lihzahrd Altar
            || pTileType == 238 //Plantera Bulb
            || pTileType == 488 //Fallen Log (Fairys)
            || pTileType == 639 //Mana Crystal
            ;
    }
}
