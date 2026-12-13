using System;
using System.Collections.Generic;
using TEdit.Geometry;

namespace TEdit.Editor;

public partial class WorldEditor
{
    /// <summary>
    /// After committing a platform miter path, override U frames to use proper
    /// stair insets, stringers, landings, and endcaps based on each tile's role.
    /// </summary>
    public void ApplyPlatformStairFrames(IReadOnlyList<Vector2Int32> path)
    {
        if (path.Count < 2) return;

        // Determine stair direction from the overall path vector
        int dx = path[path.Count - 1].X - path[0].X;
        int dy = path[path.Count - 1].Y - path[0].Y;
        int sx = Math.Sign(dx);
        int sy = Math.Sign(dy);

        short styleV = (short)(TilePicker.PlatformStyle * 18);

        // Pure vertical line → use Single frame (column 5, U=90) for all tiles
        if (dx == 0)
        {
            const int singleCol = 5;
            for (int i = 0; i < path.Count; i++)
            {
                var cur = path[i];
                if (!_world.ValidTileLocation(cur) || !_selection.IsValid(cur)) continue;
                ref var tile = ref _world.Tiles[cur.X, cur.Y];
                if (!tile.IsActive || tile.Type != 19) continue;
                tile.U = (short)(singleCol * 18);
                tile.V = styleV;
            }
            return;
        }

        // "Up-Right" when going right+up or left+down (sx*sy < 0)
        // "Up-Left" when going right+down or left+up (sx*sy > 0)
        bool isUpRight = sx * sy < 0;

        // Platform stair frame columns (U / 18)
        // Inset = top surface of stair step (3 random variants per direction)
        int[] insetCols = isUpRight
            ? new[] { 19, 21, 23 }   // Stair Inset Up-Right 1/2/3
            : new[] { 20, 22, 24 };  // Stair Inset Up-Left 1/2/3
        int stringerCol = isUpRight ? 9 : 11;     // Stringer (underside)
        int topLandingCol = isUpRight ? 12 : 13;        // Stair Top Landing R/L
        int topLandingEndcapCol = isUpRight ? 15 : 16; // Stair Top Landing R/L Endcap (solid neighbor)
        int botLandingCol = isUpRight ? 17 : 18;        // Stair Bottom Landing R/L
        const int topLandingLRCol = 14;                  // Stair Top Landing L-R (two diags meet)

        // When going upward (sy < 0), the H→V transition is at the bottom of the stairs
        // and V→H is at the top — opposite of going down. Swap landing types accordingly.
        bool goingUp = sy < 0;
        int hvLandingCol = goingUp ? botLandingCol : topLandingCol;
        int hvLandingEndcapCol = goingUp ? botLandingCol : topLandingEndcapCol;
        int vhLandingCol = goingUp ? topLandingCol : botLandingCol;
        int vhLandingEndcapCol = goingUp ? topLandingEndcapCol : botLandingCol;

        // Helper: check movement direction between two path points
        bool IsHorizontal(int idxFrom, int idxTo) =>
            path[idxTo].Y == path[idxFrom].Y && path[idxTo].X != path[idxFrom].X;
        bool IsVertical(int idxFrom, int idxTo) =>
            path[idxTo].X == path[idxFrom].X && path[idxTo].Y != path[idxFrom].Y;

        // Classify each tile using 3-tile context to distinguish transitions from staircase interior.
        // A tile is a landing only at the boundary between a straight run and the staircase.
        // Within the staircase, H-step tiles are insets and V-step tiles are stringers.
        for (int i = 0; i < path.Count; i++)
        {
            var cur = path[i];
            if (!_world.ValidTileLocation(cur) || !_selection.IsValid(cur)) continue;
            ref var tile = ref _world.Tiles[cur.X, cur.Y];
            if (!tile.IsActive || tile.Type != 19) continue;

            bool hasPrev = i > 0;
            bool hasNext = i < path.Count - 1;

            int dxPrev = hasPrev ? cur.X - path[i - 1].X : 0;
            int dyPrev = hasPrev ? cur.Y - path[i - 1].Y : 0;
            int dxNext = hasNext ? path[i + 1].X - cur.X : 0;
            int dyNext = hasNext ? path[i + 1].Y - cur.Y : 0;

            bool prevH = hasPrev && dyPrev == 0 && dxPrev != 0;
            bool prevV = hasPrev && dxPrev == 0 && dyPrev != 0;
            bool nextH = hasNext && dyNext == 0 && dxNext != 0;
            bool nextV = hasNext && dxNext == 0 && dyNext != 0;

            // 3-tile context: check directions before prev and after next
            bool prevPrevH = i >= 2 && IsHorizontal(i - 2, i - 1);
            bool prevPrevV = i >= 2 && IsVertical(i - 2, i - 1);
            bool nextNextH = i <= path.Count - 3 && IsHorizontal(i + 1, i + 2);
            bool nextNextV = i <= path.Count - 3 && IsVertical(i + 1, i + 2);

            int col;

            if (prevH && nextH)
            {
                // Flat horizontal — but check if this is the last flat tile before a staircase
                // (entry landing shifted here) or first flat tile after a staircase (exit landing)
                if (nextNextV && !goingUp)
                {
                    // Last flat H tile before staircase → entry landing (going down only;
                    // going up the entry landing shifts into the staircase instead)
                    bool outerSolid = HasSolidNeighbor(cur.X - dxPrev, cur.Y);
                    col = outerSolid ? hvLandingEndcapCol : hvLandingCol;
                }
                else if (prevPrevV && !goingUp)
                {
                    // First flat H tile after staircase → exit landing (going down only;
                    // going up the exit landing shifts into the staircase instead)
                    bool outerSolid = HasSolidNeighbor(cur.X + dxNext, cur.Y);
                    col = outerSolid ? vhLandingEndcapCol : vhLandingCol;
                }
                else
                {
                    // Normal flat — leave frame as-is
                    continue;
                }
            }
            else if (prevV && nextV)
            {
                // Vertical run — check for shifted landings from adjacent staircase
                if (nextNextH)
                {
                    // Last V tile before staircase → entry landing
                    col = hvLandingCol;
                }
                else if (prevPrevH)
                {
                    // First V tile after staircase → exit landing
                    col = vhLandingCol;
                }
                else
                {
                    // Interior straight vertical run — use Single frame (column 5)
                    col = 5;
                }
            }
            else if (!hasPrev && nextH)
            {
                // Start of path, leaving horizontally — check if next turns to staircase
                if (nextNextV)
                {
                    // Only one flat tile before staircase → entry landing
                    bool outerSolid = HasSolidNeighbor(cur.X - dxNext, cur.Y);
                    col = outerSolid ? hvLandingEndcapCol : hvLandingCol;
                }
                else
                {
                    continue; // flat
                }
            }
            else if (!hasPrev && nextV)
            {
                // Start of path, leaving vertically
                if (nextNextV)
                {
                    // Starting a straight V run → Single frame
                    col = 5;
                }
                else
                {
                    // Starting directly into staircase → landing
                    bool solidLeft = HasSolidNeighbor(cur.X - 1, cur.Y);
                    bool solidRight = HasSolidNeighbor(cur.X + 1, cur.Y);
                    col = (solidLeft || solidRight) ? hvLandingEndcapCol : hvLandingCol;
                }
            }
            else if (prevH && !hasNext)
            {
                // End of path, arriving horizontally — check if prev came from staircase
                if (prevPrevV)
                {
                    // Only one flat tile after staircase → exit landing
                    bool outerSolid = HasSolidNeighbor(cur.X + dxPrev, cur.Y);
                    col = outerSolid ? vhLandingEndcapCol : vhLandingCol;
                }
                else
                {
                    continue; // flat
                }
            }
            else if (prevV && !hasNext)
            {
                // End of path, arriving vertically — no flat run after, landing stays here
                if (prevPrevH)
                {
                    // Came from staircase → exit landing
                    col = vhLandingCol;
                }
                else
                {
                    // End of straight vertical run — Single frame
                    col = 5;
                }
            }
            else if (prevH && nextV)
            {
                // H→V direction change
                if (prevPrevH)
                {
                    if (goingUp)
                    {
                        // Going up: entry landing shifts INTO the staircase (this tile)
                        bool outerSolid = HasSolidNeighbor(cur.X - dxPrev, cur.Y);
                        col = outerSolid ? hvLandingEndcapCol : hvLandingCol;
                    }
                    else
                    {
                        // Going down: landing already on prev flat tile → this is inset
                        col = insetCols[Random.Shared.Next(insetCols.Length)];
                    }
                }
                else if (!hasPrev)
                {
                    // Start of path with no flat run → landing here
                    col = hvLandingCol;
                }
                else
                {
                    // Interior staircase H-step
                    col = goingUp ? stringerCol : insetCols[Random.Shared.Next(insetCols.Length)];
                }
            }
            else if (prevV && nextH)
            {
                // V→H direction change
                if (nextNextH)
                {
                    if (goingUp)
                    {
                        // Going up: exit landing shifts INTO the staircase (this tile)
                        bool outerSolid = HasSolidNeighbor(cur.X + dxNext, cur.Y);
                        col = outerSolid ? vhLandingEndcapCol : vhLandingCol;
                    }
                    else
                    {
                        // Going down: landing already on next flat tile → this is stringer
                        col = stringerCol;
                    }
                }
                else if (!hasNext)
                {
                    // End of path with no flat run → landing here
                    col = vhLandingCol;
                }
                else
                {
                    // Interior staircase V-step
                    col = goingUp ? insetCols[Random.Shared.Next(insetCols.Length)] : stringerCol;
                }
            }
            else
            {
                // Fallback: use inset
                col = insetCols[0];
            }

            tile.U = (short)(col * 18);
            tile.V = styleV;
        }
    }

    /// <summary>Check if a tile location has a non-platform solid block.</summary>
    private bool HasSolidNeighbor(int x, int y)
    {
        if (!_world.ValidTileLocation(new Vector2Int32(x, y))) return false;
        var t = _world.Tiles[x, y];
        return t.IsActive && t.Type != 19; // solid but not a platform
    }
}
