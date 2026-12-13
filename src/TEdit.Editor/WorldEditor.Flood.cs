using System.Collections.Generic;
using TEdit.Geometry;
using TEdit.Terraria;

namespace TEdit.Editor;

public partial class WorldEditor
{
    // Mark a complete horizontal span before queueing it so each connected span is visited once.
    public void FloodFill(Vector2Int32 seed, NotifyTileChanged notifySpan = null)
    {
        if (TilePicker.PaintMode is not (PaintMode.TileAndWall or PaintMode.Liquid) ||
            !_world.ValidTileLocation(seed) || !_selection.IsValid(seed)) return;

        BeginOperation();
        var origin = _world.Tiles[seed.X, seed.Y];
        int width = _world.TilesWide;
        var spans = new Queue<(int Left, int Right, int Y)>();

        bool Matches(int x, int y)
        {
            if (_checkTiles[y * width + x] == _checkTileGeneration || !_selection.IsValid(x, y))
                return false;

            ref var tile = ref _world.Tiles[x, y];
            if (TilePicker.PaintMode == PaintMode.Liquid)
                return (origin.LiquidAmount > 0) == (tile.LiquidAmount > 0) &&
                    origin.LiquidType == tile.LiquidType &&
                    !(tile.IsActive && WorldConfiguration.GetTileProperties(tile.Type).IsSolid);

            if ((TilePicker.TileStyleActive || TilePicker.TilePaintActive) &&
                (origin.Type != tile.Type || origin.IsActive != tile.IsActive)) return false;
            if ((TilePicker.WallStyleActive || TilePicker.WallPaintActive) &&
                (origin.Wall != tile.Wall ||
                 (origin.IsActive && (origin.Type != tile.Type || !tile.IsActive)) ||
                 (origin.Type != tile.Type && tile.IsActive &&
                    (tile.StopsWallsFloodFill() || !WorldConfiguration.GetTileProperties(tile.Type).IsFramed))))
                return false;
            if (TilePicker.BrickStyleActive && origin.BrickStyle != tile.BrickStyle) return false;
            return !TilePicker.ExtrasActive || (origin.Actuator == tile.Actuator &&
                origin.InActive == tile.InActive && origin.IsActive == tile.IsActive);
        }

        void Visit(int x, int y)
        {
            if (!Matches(x, y)) return;
            int left = x, right = x;
            while (left > 0 && Matches(left - 1, y)) left--;
            while (right + 1 < width && Matches(right + 1, y)) right++;
            bool painted = false;
            for (int col = left; col <= right; col++)
            {
                // A mask restricts changes, without splitting the connected region.
                if (MaskSettings.Passes(_world.Tiles[col, y]))
                {
                    _undo.SaveTile(_world, col, y);
                    SetPixel(col, y);
                    painted = true;
                }
                _checkTiles[y * width + col] = _checkTileGeneration;
            }
            if (painted && !SuppressNotify)
                (notifySpan ?? _notifyTileChanged)?.Invoke(left, y, 1, right - left + 1);
            spans.Enqueue((left, right, y));
        }

        Visit(seed.X, seed.Y);
        while (spans.TryDequeue(out var row))
        {
            for (int x = row.Left; x <= row.Right; x++)
            {
                if (row.Y > 0) Visit(x, row.Y - 1);
                if (row.Y + 1 < _world.TilesHigh) Visit(x, row.Y + 1);
            }
        }
        // WPF's freehand tools call SetPixel directly and maintain their own visited set.
        // Retire this fill's marks so they do not prevent a later stroke on the same area.
        BeginOperation();
    }
}
