using System.Linq;
using TEdit.Terraria;
using TEdit.Geometry;
using System.Collections.Generic;
using TEdit.Editor.Undo;
using System;
using TEdit.Terraria.Objects;
using System.Text.RegularExpressions;

namespace TEdit.Editor.Clipboard;

public partial class ClipboardBuffer : ITileData
{
    public SelectionRegion? Coverage { get; private set; }
    internal ClipboardMaterials Materials { get; set; }
    private Vector2Int32 _size;

    public ClipboardBuffer(
        Vector2Int32 size,
        bool initTiles = false,
        bool[] tileFrameImportant = null)
    {
        Size = size;
        Tiles = new Tile[size.X, size.Y];
        TileFrameImportant = tileFrameImportant ?? WorldConfiguration.SettingsTileFrameImportant;

        if (initTiles)
        {
            for (int x = 0; x < size.X; x++)
            {
                for (int y = 0; y < size.Y; y++)
                {
                    Tiles[x, y] = new Tile();
                }
            }
        }
    }

    public bool[] TileFrameImportant { get; set; }
    public Tile[,] Tiles { get; set; }

    public string Name { get; set; }
    public Vector2Int32 Size
    {
        get { return _size; }
        set
        {
            _size = value;
            Tiles = new Tile[_size.X, _size.Y];
        }
    }

    public double RenderScale { get; set; }
    public List<Chest> Chests { get; } = new();
    public List<Sign> Signs { get; } = new();
    public List<TileEntity> TileEntities { get; } = new();

    // since we are using these functions to add chests into the world we don't need to check all spots, only the anchor spot
    public Chest GetChestAtTile(int x, int y, bool findOrigin = false)
    {
        return Chests.FirstOrDefault(c => (c.X == x) && (c.Y == y));
    }

    public Sign GetSignAtTile(int x, int y, bool findOrigin = false)
    {
        return Signs.FirstOrDefault(c => (c.X == x) && (c.Y == y));
    }

    public TileEntity GetTileEntityAtTile(int x, int y, bool findOrigin = false)
    {
    	return TileEntities.FirstOrDefault(c => (c.PosX == x) && (c.PosY == y));
    }

    public static ClipboardBuffer GetSelectionBuffer(
        World world,
        RectangleInt32 area,
        bool onlyCopyFiltered        = false,
        Func<int, bool> tileFilter   = null,
        Func<int, bool> wallFilter   = null,
        Func<int, bool> liquidFilter = null,
        Func<int, bool> wireFilter   = null,
        Func<World, int, int, bool> tilePositionFilter = null,
        SelectionRegion? region = null)
    {
        var buffer = new ClipboardBuffer(
            new Vector2Int32(area.Width, area.Height),
            tileFrameImportant: world.TileFrameImportant);
        buffer.Coverage = region?.Translate(-area.X, -area.Y, new(0, 0, area.Width, area.Height));

        for (int x = 0; x < area.Width; x++)
        {
            for (int y = 0; y < area.Height; y++)
            {
                if (buffer.Coverage?.Contains(x, y) == false) continue;
                Tile curTile = world.Tiles[x + area.X, y + area.Y];

                // ---- FILTERING ----
                // If the clipboard filter is enabled, remove all non-matching filter tiles.
                if (onlyCopyFiltered)
                {
                    // A frame-specific filter needs the sprite's anchor in the source world,
                    // including when the anchor lies outside the copied rectangle.
                    if ((tileFilter != null && tileFilter(curTile.Type)) ||
                        (tilePositionFilter != null && tilePositionFilter(world, x + area.X, y + area.Y)))
                    {
                        curTile.ClearTile();
                    }

                    // Walls.
                    if (wallFilter != null && wallFilter(curTile.Wall))
                    {
                        curTile.Wall = 0;
                        curTile.WallColor = 0;
                    }

                    // Liquids.
                    if (liquidFilter != null && liquidFilter((int)curTile.LiquidType))
                    {
                        curTile.LiquidType = 0;
                        curTile.LiquidAmount = 0;
                    }

                    // Wires.
                    if (wireFilter != null && curTile.WireRed && wireFilter(1))    // Red.
                    {
                        curTile.WireRed = false;
                    }
                    if (wireFilter != null && curTile.WireBlue && wireFilter(2))   // Blue.
                    {
                        curTile.WireBlue = false;
                    }
                    if (wireFilter != null && curTile.WireGreen && wireFilter(4))  // Green.
                    {
                        curTile.WireGreen = false;
                    }
                    if (wireFilter != null && curTile.WireYellow && wireFilter(8)) // Yellow.
                    {
                        curTile.WireYellow = false;
                    }
                }
                // ---- END FILTERING ----

                // Copy chests, signs, and tile entities.
                // For vanilla types, use anchor detection; for mod tiles, use proximity search.
                bool isModTile = curTile.Type >= WorldConfiguration.TileCount;
                bool isAnchorTile = false;

                if (!isModTile)
                {
                    var anchor = world.GetAnchor(x + area.X, y + area.Y);
                    isAnchorTile = anchor.X == x + area.X && anchor.Y == y + area.Y;
                }

                if (curTile.IsChest() || isModTile)
                {
                    var data = world.GetChestAtTile(x + area.X, y + area.Y, true);
                    if (data != null)
                    {
                        // For mod tiles, the chest's world position IS the anchor.
                        // Use it to compute the buffer-relative position and deduplicate.
                        int bufChestX = isModTile ? data.X - area.X : x;
                        int bufChestY = isModTile ? data.Y - area.Y : y;

                        if ((isAnchorTile || isModTile) && buffer.Coverage?.Contains(bufChestX, bufChestY) != false && buffer.GetChestAtTile(bufChestX, bufChestY) == null)
                        {
                            var newChest = data.Copy();
                            newChest.X = bufChestX;
                            newChest.Y = bufChestY;
                            buffer.Chests.Add(newChest);
                        }
                    }
                }

                if (curTile.IsSign() || isModTile)
                {
                    var data = world.GetSignAtTile(x + area.X, y + area.Y, true);
                    if (data != null)
                    {
                        int bufSignX = isModTile ? data.X - area.X : x;
                        int bufSignY = isModTile ? data.Y - area.Y : y;

                        if ((isAnchorTile || isModTile) && buffer.Coverage?.Contains(bufSignX, bufSignY) != false && buffer.GetSignAtTile(bufSignX, bufSignY) == null)
                        {
                            var newSign = data.Copy();
                            newSign.X = bufSignX;
                            newSign.Y = bufSignY;
                            buffer.Signs.Add(newSign);
                        }
                    }
                }

                if (curTile.IsTileEntity() || isModTile)
                {
                    var data = world.GetTileEntityAtTile(x + area.X, y + area.Y, true);
                    if (data != null)
                    {
                        int bufTeX = isModTile ? data.PosX - area.X : x;
                        int bufTeY = isModTile ? data.PosY - area.Y : y;

                        if ((isAnchorTile || isModTile) && buffer.Coverage?.Contains(bufTeX, bufTeY) != false && buffer.GetTileEntityAtTile(bufTeX, bufTeY) == null)
                        {
                            var newEntity = data.Copy();
                            newEntity.PosX = (short)bufTeX;
                            newEntity.PosY = (short)bufTeY;
                            buffer.TileEntities.Add(newEntity);
                        }
                    }
                }

                buffer.Tiles[x, y] = curTile;
            }
        }

        return buffer;
    }

    // Source and destination sprites can overlap. Removing half of one footprint
    // can invalidate its neighbor, so only stop once neither layer loses cells.
    internal SelectionRegion? WritableRegion(World world, Vector2Int32 anchor, PasteOptions options,
        SelectionRegion? destination, int width, int height)
    {
        if (Coverage == null && destination == null) return null;
        bool resized = Size.X != width || Size.Y != height;
        var box = RectangleInt32.Intersect(new(0, 0, width, height),
            new(-anchor.X, -anchor.Y, world.TilesWide, world.TilesHigh));
        if (!resized && Coverage != null) box = RectangleInt32.Intersect(box, Coverage.Bounds);
        if (destination != null)
        {
            var clip = destination.Bounds;
            clip.Offset(-anchor.X, -anchor.Y);
            box = RectangleInt32.Intersect(box, clip);
        }
        static bool Framed(in Tile tile) => tile.IsActive && tile.Type < WorldConfiguration.TileCount &&
            WorldConfiguration.GetTileProperties(tile.Type).IsFramed;
        bool checkFootprints = false;
        var allowed = SelectionRegion.FromPredicate(box, (x, y) =>
        {
            int wx = x + anchor.X, wy = y + anchor.Y;
            if (destination?.Contains(wx, wy) == false) return false;
            int sx = (int)((long)x * Size.X / width), sy = (int)((long)y * Size.Y / height);
            if (Coverage?.Contains(sx, sy) == false) return false;
            var tile = Tiles[sx, sy];
            if (resized && WorldConfiguration.GetTileProperties(tile.Type).IsFramed) tile.ClearTile();
            ref var target = ref world.Tiles[wx, wy];
            if ((!options.PasteEmpty && tile.IsEmpty) || (!options.PasteOverTiles && !target.IsEmpty)) return false;
            checkFootprints = checkFootprints || (!resized && options.PasteSprites && Framed(tile)) || Framed(target);
            return true;
        });
        if (!checkFootprints) return allowed;

        while (allowed.Count > 0)
        {
            var prior = allowed;
            Func<int, int, bool> source = prior.Contains;
            Func<int, int, bool> target = (x, y) => source(x - anchor.X, y - anchor.Y);
            allowed = SelectionRegion.FromPredicate(prior.Bounds, (x, y) =>
                source(x, y) &&
                (resized || !options.PasteSprites || SelectionFootprints.Fits(Tiles, TileFrameImportant, x, y, source)) &&
                SelectionFootprints.Fits(world.Tiles, world.TileFrameImportant, anchor.X + x, anchor.Y + y, target));
            if (allowed.Count == prior.Count) break;
        }
        return allowed;
    }

    public void Paste(
        World world,
        Vector2Int32 anchor,
        IUndoManager? undo,
        PasteOptions? pasteOptions = null,
        string? undoLabel = null,
        SelectionRegion? destination = null)
    {
        if (pasteOptions?.HasAction != true) { return; } // nothing to do
        var mapping = Materials?.Resolve(world.TwldData);
        var allowed = WritableRegion(world, anchor, pasteOptions, destination, Size.X, Size.Y);

        for (int x = 0; x < Size.X; x++)
        {
            for (int y = 0; y < Size.Y; y++)
            {
                if (allowed?.Contains(x, y) == false) continue;
                int worldX = x + anchor.X;
                int worldY = y + anchor.Y;

                if (!world.ValidTileLocation(new Vector2Int32(worldX, worldY))) { continue; }

                var pasteTile = Tiles[x, y];
                ref var worldTile = ref world.Tiles[worldX, worldY];

                if (pasteTile.IsEmpty && !pasteOptions.PasteEmpty)
                {
                    // skip pasting empty tile if paste empty is not set
                    continue;
                }

                if (!worldTile.IsEmpty && !pasteOptions.PasteOverTiles)
                {
                    // skip non-empty tiles if paste over tiles is not set
                    continue;
                }

                bool tileAvailable = mapping == null || mapping.MapTile(ref pasteTile);
                bool wallAvailable = mapping == null || mapping.MapWall(ref pasteTile);
                bool partial = !tileAvailable || !wallAvailable;
                bool foreground = tileAvailable && CanPasteForeground(pasteOptions, pasteTile);
                bool wall = wallAvailable && pasteOptions.PasteWalls;
                bool liquids = pasteOptions.PasteLiquids;
                bool wires = pasteOptions.PasteWires;
                bool actuator = pasteOptions.PasteWires && tileAvailable;
                if (partial)
                {
                    // A skipped layer is not air. Preserve unrelated content in partially compatible cells.
                    foreground &= pasteTile.IsActive;
                    wall &= pasteTile.Wall != 0;
                    liquids &= pasteTile.HasLiquid;
                    wires &= pasteTile.HasWire;
                    actuator &= pasteTile.Actuator || pasteTile.InActive;
                    if (!foreground && !wall && !liquids && !wires && !actuator) continue;
                }

                undo?.SaveTile(world, worldX, worldY);

                UpdateWorldTileFromBuffer(ref worldTile, pasteTile, foreground, wall, liquids, wires, actuator);
                if (partial && !foreground) continue;

                // Remove orphaned container entries after tile update
                // (tile type has changed, so orphaned entries can be detected)
                world.RemoveOrphanedContainerAt(worldX, worldY);

                // PasteOverTiles was already enforced above. Container metadata
                // must still be copied when a sprite is pasted into empty space.
                if (pasteOptions.PasteSprites)
                {
                    UpdateContainers(world, x, y, worldX, worldY, pasteTile);
                }
            }
        }

        undo?.SaveUndoAsync(undoLabel);
    }

    private void UpdateContainers(World world, int x, int y, int worldX, int worldY, Tile pasteTile)
    {
        bool isModTile = pasteTile.Type >= WorldConfiguration.TileCount;

        // Add new chest data
        if (pasteTile.IsChest() || isModTile)
        {
            var data = GetChestAtTile(x, y);
            if (data != null)
            {
                var existingChest = world.GetChestAtTile(worldX, worldY);
                if (existingChest != null) { world.Chests.Remove(existingChest); }

                var newChest = data.Copy();
                newChest.X = worldX;
                newChest.Y = worldY;
                world.Chests.Add(newChest);
            }
        }

        // Add new sign data — remove existing then add (matches chest behavior)
        if (pasteTile.IsSign() || isModTile)
        {
            var existingSign = world.GetSignAtTile(worldX, worldY);
            if (existingSign != null) { world.Signs.Remove(existingSign); }

            var data = GetSignAtTile(x, y);
            if (data != null)
            {
                var newSign = data.Copy();
                newSign.X = worldX;
                newSign.Y = worldY;
                world.Signs.Add(newSign);
            }
        }

        // Add new tile entity data — remove existing then add (matches chest behavior)
        if (pasteTile.IsTileEntity() || isModTile)
        {
            var data = GetTileEntityAtTile(x, y);
            if (data != null)
            {
                var newEntity = data.Copy();
                newEntity.PosX = (short)(worldX);
                newEntity.PosY = (short)(worldY);
                // Reuse the destination ID on replacement and allocate a fresh
                // world-local ID when pasting a new entity.
                TileEntity.PlaceEntity(newEntity, world);
            }
            else if (world.GetTileEntityAtTile(worldX, worldY) is { } existingEntity)
            {
                world.TileEntities.Remove(existingEntity);
            }
        }
    }

    private static bool CanPasteForeground(PasteOptions pasteOptions, Tile pasteTile)
    {
        // paste regular tiles or sprites if pasteSprites active
        // For mod tiles (beyond vanilla SettingsTileFrameImportant range), check TileProperties
        bool isFrameImportant;
        if (pasteTile.Type < WorldConfiguration.SettingsTileFrameImportant.Length)
        {
            isFrameImportant = WorldConfiguration.SettingsTileFrameImportant[pasteTile.Type];
        }
        else if (pasteTile.Type < WorldConfiguration.TileProperties.Count)
        {
            isFrameImportant = WorldConfiguration.TileProperties[pasteTile.Type].IsFramed;
        }
        else
        {
            isFrameImportant = false; // unknown tile — treat as solid
        }

        return isFrameImportant ? pasteOptions.PasteSprites : pasteOptions.PasteTiles;
    }

    private static void UpdateWorldTileFromBuffer(ref Tile worldTile, Tile pasteTile,
        bool foreground, bool wall, bool liquids, bool wires, bool actuator)
    {
        if (foreground)
        {
            worldTile.CopyForegroundFrom(pasteTile);
        }

        if (wall)
        {
            worldTile.Wall            = pasteTile.Wall;
            worldTile.WallColor       = pasteTile.WallColor;
            worldTile.FullBrightWall  = pasteTile.FullBrightWall;
            worldTile.InvisibleWall   = pasteTile.InvisibleWall;
        }

        if (liquids)
        {
            worldTile.LiquidAmount    = pasteTile.LiquidAmount;
            worldTile.LiquidType      = pasteTile.LiquidType;
        }

        if (wires)
        {
            worldTile.WireRed         = pasteTile.WireRed;
            worldTile.WireGreen       = pasteTile.WireGreen;
            worldTile.WireBlue        = pasteTile.WireBlue;
            worldTile.WireYellow      = pasteTile.WireYellow;
        }
        if (actuator)
        {
            worldTile.Actuator        = pasteTile.Actuator;
            worldTile.InActive        = pasteTile.InActive;
        }
    }

    public ClipboardBuffer Clone()
    {
        var clone = new ClipboardBuffer(Size, tileFrameImportant: TileFrameImportant);
        clone.Materials = Materials;
        clone.Coverage = Coverage;
        clone.Name = Name;
        clone.RenderScale = RenderScale;
        for (int x = 0; x < Size.X; x++)
            for (int y = 0; y < Size.Y; y++)
                clone.Tiles[x, y] = Tiles[x, y];
        foreach (var c in Chests) clone.Chests.Add(c.Copy());
        foreach (var s in Signs) clone.Signs.Add(s.Copy());
        foreach (var te in TileEntities) clone.TileEntities.Add(te.Copy());
        return clone;
    }

    public ClipboardBuffer Resize(int newWidth, int newHeight)
    {
        if (newWidth <= 0 || newHeight <= 0) return this;
        if (newWidth == Size.X && newHeight == Size.Y) return Clone();

        var resized = new ClipboardBuffer(new Vector2Int32(newWidth, newHeight), tileFrameImportant: TileFrameImportant);
        var claimed = new bool[Size.X, Size.Y];
        for (int x = 0; x < newWidth; x++)
        {
            int srcX = (int)((x * (double)Size.X) / newWidth);
            srcX = Math.Min(srcX, Size.X - 1);
            for (int y = 0; y < newHeight; y++)
            {
                int srcY = (int)((y * (double)Size.Y) / newHeight);
                srcY = Math.Min(srcY, Size.Y - 1);
                var tile = Tiles[srcX, srcY];

                // Kill sprites (same as Rotate)
                var tileProperties = WorldConfiguration.GetTileProperties(tile.Type);
                if (tileProperties.IsFramed)
                    tile.ClearTile();

                // First dest tile keeps the original style; duplicates become full blocks
                if (claimed[srcX, srcY])
                    tile.BrickStyle = BrickStyle.Full;
                else
                    claimed[srcX, srcY] = true;

                resized.Tiles[x, y] = tile;
            }
        }
        // Chests/Signs/TileEntities are position-dependent — don't copy them (same as Rotate)
        if (Coverage != null)
            resized.Coverage = SelectionRegion.FromPredicate(new(0, 0, newWidth, newHeight),
                (x, y) => Coverage.Contains((int)((long)x * Size.X / newWidth), (int)((long)y * Size.Y / newHeight)));
        if (Materials != null) resized.Materials = new ClipboardMaterials(resized, Materials.Source);
        return resized;
    }

    public ClipboardBuffer FlipX() => Flip(this, true, false);
    public ClipboardBuffer FlipY() => Flip(this, false, false);
    public ClipboardBuffer Rotate() => Flip(this, false, true);

    public static ClipboardBuffer Flip(ClipboardBuffer buffer, bool flipX, bool rotate)
    {
        ClipboardBuffer flippedBuffer = new ClipboardBuffer(buffer.Size, tileFrameImportant: buffer.TileFrameImportant);
        var tileFrameProps = new Dictionary<Vector2Int32, (TileProperty Tile, FrameProperty Frame)>();
        // var spriteSizes = new Dictionary<Vector2Int32, Vector2Short>();
        int maxX = buffer.Size.X - 1;
        int maxY = buffer.Size.Y - 1;
        for (int x = 0; x <= maxX; x++)
        {
            for (int y = 0; y <= maxY; y++)
            {
                int bufferX;
                int bufferY;

                if (flipX)
                {
                    bufferX = maxX - x;
                    bufferY = y;
                }
                else
                {
                    bufferX = x;
                    bufferY = maxY - y;
                }

                Tile tile = buffer.Tiles[x, y];
                var tileProperties = WorldConfiguration.GetTileProperties(tile.Type);

                // locate all the sprites and make a list
                if (!rotate && tile.IsActive && tileProperties.IsFramed)
                {
                    var loc = new Vector2Int32(x, y);
                    if (tileProperties.IsOrigin(tile.GetUV(), out var frameProp))
                    {
                        tileFrameProps[loc] = (tileProperties, frameProp);
                    }
                }

                if (flipX)
                {
                    //  Ignore multi-width objects when flipping on x-axis

                    // Flip brick-style
                    switch (tile.BrickStyle)
                    {
                        case BrickStyle.SlopeTopRight:
                            tile.BrickStyle = BrickStyle.SlopeTopLeft;
                            break;
                        case BrickStyle.SlopeTopLeft:
                            tile.BrickStyle = BrickStyle.SlopeTopRight;
                            break;
                        case BrickStyle.SlopeBottomRight:
                            tile.BrickStyle = BrickStyle.SlopeBottomLeft;
                            break;
                        case BrickStyle.SlopeBottomLeft:
                            tile.BrickStyle = BrickStyle.SlopeBottomRight;
                            break;
                    }
                }
                else
                {
                    //  Ignore multi-height tiles when flipping on y-axis

                    // Flip brick-style
                    switch (tile.BrickStyle)
                    {
                        case BrickStyle.SlopeTopRight:
                            tile.BrickStyle = BrickStyle.SlopeBottomRight;
                            break;
                        case BrickStyle.SlopeTopLeft:
                            tile.BrickStyle = BrickStyle.SlopeBottomLeft;
                            break;
                        case BrickStyle.SlopeBottomRight:
                            tile.BrickStyle = BrickStyle.SlopeTopRight;
                            break;
                        case BrickStyle.SlopeBottomLeft:
                            tile.BrickStyle = BrickStyle.SlopeTopLeft;
                            break;
                    }
                }

                // Swap conveyor belt direction on mirror (not rotation)
                if (!rotate)
                {
                    if (tile.Type == 421) tile.Type = 422;
                    else if (tile.Type == 422) tile.Type = 421;
                }

                // Store tile AFTER modifications (Tile is a struct/value type)
                flippedBuffer.Tiles[bufferX, bufferY] = tile;
            }
        }

        foreach (var item in tileFrameProps)
        {
            var tileProp = item.Value.Tile;
            var frameProp = item.Value.Frame;
            var tileSize = tileProp.GetFrameSize(frameProp.UV.Y);
            var flipOrigin = FlipFramed(buffer.Size, item.Key, tileSize, flipX);

            // Find the sprite symmetrical to the current sprite.
            FrameProperty flipFrame = null;
            if (frameProp.Anchor != FrameAnchor.None && frameProp.Anchor != FrameAnchor.Center)
            {
                var findAnchor = FrameAnchor.None;
                if (flipX && (frameProp.Anchor == FrameAnchor.Left || frameProp.Anchor == FrameAnchor.Right))
                {
                    findAnchor = frameProp.Anchor == FrameAnchor.Left ? FrameAnchor.Right : FrameAnchor.Left;
                }
                else if(!flipX && (frameProp.Anchor == FrameAnchor.Top || frameProp.Anchor == FrameAnchor.Bottom))
                {
                    findAnchor = frameProp.Anchor == FrameAnchor.Top ? FrameAnchor.Bottom : FrameAnchor.Top;
                }
                if (findAnchor != FrameAnchor.None)
                {
                    var findFrames = tileProp.Frames.Where(f =>
                        f.Anchor == findAnchor &&
                        (f.Name == frameProp.Name || f.Name == FlipName(frameProp.Name ?? "", flipX)) &&
                        (f.Variety == frameProp.Variety || f.Variety == FlipName(frameProp.Variety ?? "", flipX)) &&
                        f != frameProp
                    ).ToList();
                    if (findFrames.Count == 1) flipFrame = findFrames.First();
                }
            }
            else if (IsFlipName(frameProp.Name ?? "", flipX) || IsFlipName(frameProp.Variety ?? "", flipX))
            {
                var findFrames = tileProp.Frames.Where(f =>
                    (f.Name == frameProp.Name || f.Name == FlipName(frameProp.Name ?? "", flipX)) &&
                    (f.Variety == frameProp.Variety || f.Variety == FlipName(frameProp.Variety ?? "", flipX)) &&
                    !(f.Name == frameProp.Name && f.Variety == frameProp.Variety) &&
                    f != frameProp
                ).ToList();
                if (findFrames.Count == 1) flipFrame = findFrames.First();
            }

            // Flip the Sprite based on the name, Variety, and Anchor.
            var sprite = flipFrame == null ? null :
                WorldConfiguration.FindSprite(tileProp.Id)?.Styles.FirstOrDefault(s => s.UV == flipFrame.UV);
            if (sprite != null)
            {
                Vector2Short[,] tiles = sprite.GetTiles();

                for (int x = 0; x < sprite.SizeTiles.X; x++)
                {
                    int tilex = x + flipOrigin.X;
                    for (int y = 0; y < sprite.SizeTiles.Y; y++)
                    {
                        try
                        {
                            int tiley = y + flipOrigin.Y;
                            Tile curTile = flippedBuffer.Tiles[tilex, tiley];
                            curTile.IsActive = true;
                            curTile.Type = sprite.Tile;
                            curTile.U = tiles[x, y].X;
                            curTile.V = tiles[x, y].Y;
                            flippedBuffer.Tiles[tilex, tiley] = curTile;
                        }
                        catch (Exception ex)
                        {
                            System.Diagnostics.Debug.WriteLine($"Sprite flip error: {ex.Message}");
                        }
                    }
                }
            }
            // Copy the Sprite without flip.
            else
            {
                for (int y = 0; y < tileSize.Y; y++)
                {
                    int sourceY = y + item.Key.Y;
                    int targetY = y + flipOrigin.Y;

                    for (int x = 0; x < tileSize.X; x++)
                    {
                        try
                        {
                            int sourceX = x + item.Key.X;
                            int targetX = x + flipOrigin.X;

                            Tile sourceTile = buffer.Tiles[sourceX, sourceY];
                            Tile targetTile = flippedBuffer.Tiles[targetX, targetY];

                            targetTile.IsActive = sourceTile.IsActive;
                            targetTile.Type = sourceTile.Type;
                            targetTile.U = sourceTile.U;
                            targetTile.V = sourceTile.V;
                            flippedBuffer.Tiles[targetX, targetY] = targetTile;

                            /*
                            if (targetTile.Type == (uint)TileType.JunctionBox)
                            {
                                if (targetTile.U == 18) { targetTile.U = 36; }
                                else if (targetTile.U == 36) { targetTile.U = 18; }
                            }
                            */
                        }
                        catch (Exception ex)
                        {
                            System.Diagnostics.Debug.WriteLine($"Sprite flip error: {ex.Message}");
                        }
                    }
                }
            }
        }

        if (rotate)
        {
            ClipboardBuffer rotatedBuffer = new ClipboardBuffer(new Vector2Int32(flippedBuffer.Size.Y, flippedBuffer.Size.X),
                tileFrameImportant: buffer.TileFrameImportant);
            // Attempt to make a new buffer
            int FlipmaxX = flippedBuffer.Size.X - 1;
            int FlipmaxY = flippedBuffer.Size.Y - 1;

            // Get buffer horizontal
            for (int x = 0; x <= FlipmaxX; x++)
            {
                // Get buffer vertical
                for (int y = 0; y <= FlipmaxY; y++)
                {
                    // Offet tiles 90
                    Tile tile = flippedBuffer.Tiles[x, y];
                    var tileProperties = WorldConfiguration.GetTileProperties(tile.Type);

                    // kill sprites
                    if (tileProperties.IsFramed)
                    {
                        tile.ClearTile();
                    }
                    rotatedBuffer.Tiles[y, x] = (Tile)tile; // Flipping x & y causes a rotation of 90 to the right
                }
            }

            // Replace Buffers
            if (buffer.Materials != null)
                rotatedBuffer.Materials = new ClipboardMaterials(rotatedBuffer, buffer.Materials.Source);
            if (buffer.Coverage != null)
                rotatedBuffer.Coverage = SelectionRegion.FromPredicate(new(0, 0, maxY + 1, maxX + 1),
                    (x, y) => buffer.Coverage.Contains(y, maxY - x));
            return rotatedBuffer;
        }

        // A staged paste shares its source schematic. Mirror detached copies at
        // the same origin as the sprite, including 3-wide dressers.
        Vector2Int32 Mirror(int x, int y, Vector2Short fallback)
        {
            var origin = new Vector2Int32(x, y);
            var size = tileFrameProps.TryGetValue(origin, out var sprite)
                ? sprite.Tile.GetFrameSize(sprite.Frame.UV.Y) : fallback;
            return FlipFramed(buffer.Size, origin, size, flipX);
        }

        foreach (var chest in buffer.Chests)
        {
            var origin = Mirror(chest.X, chest.Y, new Vector2Short(2, 2));
            var copy = chest.Copy();
            copy.X = origin.X;
            copy.Y = origin.Y;
            flippedBuffer.Chests.Add(copy);
        }

        foreach (var sign in buffer.Signs)
        {
            var origin = Mirror(sign.X, sign.Y, new Vector2Short(2, 2));
            var copy = sign.Copy();
            copy.X = origin.X;
            copy.Y = origin.Y;
            flippedBuffer.Signs.Add(copy);
        }

        foreach (var entity in buffer.TileEntities)
        {
            var size = WorldConfiguration.GetTileProperties((int)entity.TileType).GetFrameSize(0);
            var origin = Mirror(entity.PosX, entity.PosY, size);
            var copy = entity.Copy();
            copy.Id = entity.Id;
            copy.PosX = (short)origin.X;
            copy.PosY = (short)origin.Y;
            flippedBuffer.TileEntities.Add(copy);
        }
        if (buffer.Coverage != null)
            flippedBuffer.Coverage = SelectionRegion.FromPredicate(new(0, 0, maxX + 1, maxY + 1),
                (x, y) => buffer.Coverage.Contains(flipX ? maxX - x : x, flipX ? y : maxY - y));
        flippedBuffer.Materials = buffer.Materials;
        return flippedBuffer;
    }

    private static bool IsFlipName(string name, bool flipX)
    {
        if (flipX) return name.Contains("Left") || name.Contains("Right");
        else return name.Contains("Top") || name.Contains("Bottom") || name.Contains("Up") || name.Contains("Down");
    }

    private static string FlipName(string name, bool flipX)
    {
        if (flipX)
        {
            return Regex.Replace(name, "Right|Left", m => {
                return m.Value switch
                {
                    "Right" => "Left",
                    "Left" => "Right",
                    _ => "",
                };
            });
        }
        else
        {
            return Regex.Replace(name, "Bottom|Top|Down|Up", m => {
                return m.Value switch
                {
                    "Bottom" => "Top",
                    "Top" => "Bottom",
                    "Up" => "Down",
                    "Down" => "Up",
                    _ => "",
                };
            });
        }
    }

    private static Vector2Int32 FlipFramed(Vector2Int32 totalSize, Vector2Int32 origin, Vector2Short spriteSize, bool flipX)
    {
        var maxX = totalSize.X - 1;
        var maxY = totalSize.Y - 1;

        int bufferX;
        int bufferY;

        if (flipX)
        {
            // flip
            bufferX = maxX - origin.X - (spriteSize.X - 1);
            bufferY = origin.Y;
        }
        else
        {
            bufferX = origin.X;
            bufferY = maxY - origin.Y - (spriteSize.Y - 1);
        }

        return new Vector2Int32(bufferX, bufferY);
    }
}
