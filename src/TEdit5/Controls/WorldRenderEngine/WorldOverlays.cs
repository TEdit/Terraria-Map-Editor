using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using TEdit.Render;
using TEdit.Terraria;
using TEdit.Terraria.Objects;
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Tools;

namespace TEdit5.Controls.WorldRenderEngine;

internal static class WorldOverlays
{
    public static void Draw(DocumentViewModel doc, SpriteBatch batch, WorldTextures textures,
        float left, float top, float zoom, bool hover, bool capture = false, bool textured = false)
    {
        var pixel = textures.WhitePixelTexture;
        var viewport = batch.GraphicsDevice.Viewport;
        var world = doc.World;
        int x0 = Math.Max(0, (int)Math.Floor(left)), y0 = Math.Max(0, (int)Math.Floor(top));
        int x1 = Math.Min(world.TilesWide, (int)Math.Ceiling(left + viewport.Width / zoom));
        int y1 = Math.Min(world.TilesHigh, (int)Math.Ceiling(top + viewport.Height / zoom));
        int X(int x) => (int)MathF.Round((x - left) * zoom);
        int Y(int y) => (int)MathF.Round((y - top) * zoom);
        void Box(int x, int y, int w, int h, Color color, bool shade = false)
        {
            int l = X(x), t = Y(y);
            int width = Math.Max(1, X(x + w) - l), height = Math.Max(1, Y(y + h) - t);
            if (shade) batch.Draw(pixel, new Rectangle(l, t, width, height), color * .18f);
            batch.Draw(pixel, new Rectangle(l, t, width, 1), color);
            batch.Draw(pixel, new Rectangle(l, t + height - 1, width, 1), color);
            batch.Draw(pixel, new Rectangle(l, t, 1, height), color);
            batch.Draw(pixel, new Rectangle(l + width - 1, t, 1, height), color);
        }

        if (doc.Layers.ShowGrid && zoom > doc.Layers.TextureVisibilityZoomLevel)
            DrawGrid(batch, textures.Grid, doc.Layers, left, top, zoom, Math.Max(0, x0 - 1), Math.Max(0, y0 - 1), x1, y1);
        if (doc.Layers.ShowPoints)
        {
            foreach (var npc in world.NPCs)
            {
                int id = npc.SpriteId;
                int x = X(npc.Home.X), y = Y(npc.Home.Y);
                if (x > viewport.Width || y < 0 || x < -zoom * 16 || y > viewport.Height + zoom * 16) continue;
                bool town = doc.Layers.ShowTextures && id >= 0 &&
                    WorldConfiguration.BestiaryData?.NpcById.TryGetValue(id, out var data) == true && data.IsTownNpc;
                var texture = town
                    ? textures.Npc(id, npc.TownNpcVariationIndex, world.PartyingNPCs.Contains(id),
                        id < world.ShimmeredTownNPCs.Count && world.ShimmeredTownNPCs[id] != 0)
                    : textures.GetMisc($"NPC_{id}");
                if (texture == textures.DefaultTexture)
                {
                    batch.Draw(pixel, new Rectangle(x - 6, y, 13, 2), Color.Gold);
                    batch.Draw(pixel, new Rectangle(x, y - 6, 2, 13), Color.Gold);
                    continue;
                }
                WorldConfiguration.NpcById.TryGetValue(id, out var info);
                var rect = info?.SourceRect ?? default;
                var source = rect.Width > 0 ? Rectangle.Intersect(texture.Bounds, new Rectangle(rect.X, rect.Y, rect.Width, rect.Height))
                    : town ? new Rectangle(0, 0, texture.Width, Math.Min(texture.Height, 55)) : texture.Bounds;
                if (source.Width <= 0 || source.Height <= 0) continue;
                float scale = Math.Max(.5f, zoom / 16);
                int offsetY = town || rect.Width > 0 ? info?.TileOffsetY ?? 0 : 0;
                batch.Draw(texture, new Vector2((npc.Home.X - left) * zoom, (npc.Home.Y - top + offsetY) * zoom - source.Height * scale),
                    source, town || rect.Width > 0 ? Color.White : Color.White * .5f, 0, Vector2.Zero, scale, SpriteEffects.None, 0);
            }
            void Mark(Texture2D marker, int x, int y, Color tint) =>
                batch.Draw(marker, new Vector2(X(x) - 10, Y(y) - 34), tint * .5f);
            Mark(textures.Spawn, world.SpawnX, world.SpawnY, Color.White);
            Mark(textures.Dungeon, world.DungeonX, world.DungeonY, Color.White);
            if (world.TeamBasedSpawnsSeed)
            {
                ReadOnlySpan<Color> teams = [new(236,240,241), new(231,76,60), new(46,204,113),
                    new(52,152,219), new(241,196,15), new(233,30,158)];
                for (int i = 0; i < Math.Min(teams.Length, world.TeamSpawns.Count); i++)
                {
                    var p = world.TeamSpawns[i];
                    if ((p.X == 0 && p.Y == 0) || (p.X == world.SpawnX && p.Y == world.SpawnY)) continue;
                    Mark(textures.Spawn, p.X, p.Y, teams[i]);
                }
            }
        }
        if (capture) return;
        if (doc.ToolSelection.WireTraceHighlight is { Count: > 0 } trace)
        {
            var tint = doc.ToolSelection.WireTraceColor switch
            {
                1 => new Color(255, 80, 80),
                2 => new Color(80, 80, 255),
                3 => new Color(80, 255, 80),
                4 => new Color(255, 255, 80),
                _ => Color.White
            };
            foreach (var tile in trace)
            {
                if (tile.X < x0 || tile.X >= x1 || tile.Y < y0 || tile.Y >= y1) continue;
                int x = X(tile.X), y = Y(tile.Y);
                batch.Draw(pixel, new Rectangle(x, y, Math.Max(1, X(tile.X + 1) - x),
                    Math.Max(1, Y(tile.Y + 1) - y)), tint * .4f);
            }
        }
        if (doc.Selection.IsActive)
        {
            var s = doc.Selection.SelectionArea;
            var tint = Color.FromNonPremultiplied(0, 128, 255, doc.ShowMaskPreview ? 40 : 128);
            if (doc.Selection.Shape is { } region)
            {
                foreach (var (x, y, width) in region.Runs(new(x0, y0, x1 - x0, y1 - y0)))
                    batch.Draw(pixel, new Rectangle(X(x), Y(y), Math.Max(1, X(x + width) - X(x)),
                        Math.Max(1, Y(y + 1) - Y(y))), tint);
            }
            else batch.Draw(pixel, new Rectangle(X(s.X), Y(s.Y), Math.Max(1, X(s.Right) - X(s.X)),
                Math.Max(1, Y(s.Bottom) - Y(s.Y))), tint);
        }
        if (doc.ToolSelection.ShowSelection && doc.ToolSelection.Settings.Selection.Path is { Count: > 0 } path)
        {
            Vector2 Center(int x, int y) => new(X(x) + zoom / 2, Y(y) + zoom / 2);
            void Edge(Vector2 start, Vector2 end)
            {
                var d = end - start;
                batch.Draw(pixel, start, null, Color.White, MathF.Atan2(d.Y, d.X), Vector2.Zero,
                    new Vector2(d.Length(), 1.5f), SpriteEffects.None, 0);
            }
            for (int i = 0; i < path.Count; i++)
            {
                var v = Center(path[i].X, path[i].Y);
                if (i > 0) Edge(Center(path[i - 1].X, path[i - 1].Y), v);
                batch.Draw(pixel, new Rectangle((int)v.X - 2, (int)v.Y - 2, 5, 5), Color.Cyan);
            }
            if (hover)
            {
                var cursor = Center((int)doc.CursorTileCoordinate.X, (int)doc.CursorTileCoordinate.Y);
                Edge(Center(path[^1].X, path[^1].Y), cursor);
                if (path.Count >= 2) Edge(cursor, Center(path[0].X, path[0].Y));
            }
        }
        if (doc.ToolSelection is { CanApplyShape: true } drawing && zoom >= 1)
        {
            var palette = WorldPalettes.Get(doc.Layers.ColorMode);
            var primary = TEdit.Configuration.PaintModePreferences.Capture(drawing.TilePicker, drawing.MaskSettings);
            Preview(drawing.Drawing.Footprint(doc), primary, Color.Cyan);
            if (drawing.Drawing.TwoTone && drawing.Library.Secondary is { } secondary)
                Preview(drawing.Drawing.Background(doc), secondary.Paint, Color.Gold);

            void Preview(TEdit.Editor.SelectionRegion region, TEdit.Configuration.PaintModePreferences paint, Color fallback)
            {
                if (region.Count == 0) return;
                var sample = ShapePreview.Sample(paint);
                Color color = sample is { } tile ? PixelMap.GetTileColor(tile, Color.Transparent, palette: palette)
                    : paint.IsEraser ? Color.OrangeRed : fallback;
                Texture2D? texture = null;
                Rectangle source = default;
                if (textured && zoom >= 4 && sample is { } material)
                {
                    // Use the same representative cells as the material picker. Neighbor framing
                    // happens after Apply and never touches the world during the drag.
                    bool wall = !material.IsActive;
                    var sheet = wall ? textures.GetWall(material.Wall) : textures.GetTile(material.Type);
                    source = ShapePreview.Source(wall);
                    if (sheet != textures.DefaultTexture && sheet.Bounds.Contains(source))
                    {
                        texture = sheet;
                        color = material.TileColor == 0 && material.WallColor == 0 ? Color.White :
                            Color.Lerp(Color.White, color, .85f);
                    }
                }
                var tint = color * (sample == null ? .5f : .86f);
                foreach (var (x, y, width) in region.Runs(new(x0, y0, x1 - x0, y1 - y0)))
                {
                    int col = x;
                    while (col < x + width)
                    {
                        while (col < x + width && !Eligible(col, y)) col++;
                        int start = col;
                        while (col < x + width && Eligible(col, y)) col++;
                        if (start == col) continue;
                        int row = Y(y), height = Math.Max(1, Y(y + 1) - row);
                        if (texture == null)
                            batch.Draw(pixel, new Rectangle(X(start), row, Math.Max(1, X(col) - X(start)), height), tint);
                        else
                            for (int i = start; i < col; i++)
                                batch.Draw(texture, new Rectangle(X(i), row, X(i + 1) - X(i), height), source, tint);
                    }
                }
            }
            bool Eligible(int x, int y) => doc.Selection.IsValid(x, y) && drawing.MaskSettings.Passes(world.Tiles[x, y]);
        }
        if (doc.Paste is { } paste && (!doc.InstantPaste || hover))
        {
            textures.Paste.Draw(batch, world, paste, left, top, zoom, x0, y0, x1, y1);
            int l = X(paste.X), t = Y(paste.Y), r = X(paste.X + paste.Width), b = Y(paste.Y + paste.Height);
            int stroke = Math.Max(1, (int)(zoom * .25f));
            int mx = (l + r) / 2, my = (t + b) / 2;
            foreach (int edge in (ReadOnlySpan<int>)[t, b - stroke])
            {
                batch.Draw(pixel, new Rectangle(l, edge, mx - l, stroke), Color.White);
                batch.Draw(pixel, new Rectangle(mx, edge, r - mx, stroke), Color.Black);
            }
            foreach (int edge in (ReadOnlySpan<int>)[l, r - stroke])
            {
                batch.Draw(pixel, new Rectangle(edge, t, stroke, my - t), Color.White);
                batch.Draw(pixel, new Rectangle(edge, my, stroke, b - my), Color.Black);
            }
            if (!doc.InstantPaste && paste.Width * zoom >= 6 && paste.Height * zoom >= 6)
            {
                int size = Math.Max(4, (int)(zoom * .5f));
                for (int i = 0; i <= 2; i++)
                for (int j = 0; j <= 2; j++)
                {
                    if (i == 1 && j == 1) continue;
                    int x = X(paste.X) + (int)MathF.Round(i * paste.Width * zoom / 2) - size / 2;
                    int y = Y(paste.Y) + (int)MathF.Round(j * paste.Height * zoom / 2) - size / 2;
                    batch.Draw(pixel, new Rectangle(x - 1, y - 1, size + 2, size + 2), Color.Black * (200f / 255));
                    batch.Draw(pixel, new Rectangle(x, y, size, size), Color.White * (200f / 255));
                }
            }
        }
        if (doc.Inspection.CurrentResult is { } result)
        {
            int size = Math.Clamp((int)(zoom * 3), 24, 48);
            int x = (int)((result.X + .5f - left) * zoom - size / 2);
            int y = (int)((result.Y + .5f - top) * zoom - size / 2);
            batch.Draw(pixel, new Rectangle(x, y, size, 3), Color.Red);
            batch.Draw(pixel, new Rectangle(x, y + size - 3, size, 3), Color.Red);
            batch.Draw(pixel, new Rectangle(x, y, 3, size), Color.Red);
            batch.Draw(pixel, new Rectangle(x + size - 3, y, 3, size), Color.Red);
        }
        if (hover && doc.Paste == null)
        {
            var tools = doc.ToolSelection;
            int cx = (int)doc.CursorTileCoordinate.X, cy = (int)doc.CursorTileCoordinate.Y;
            Rectangle Destination(int x, int y, int w, int h) =>
                new(X(x), Y(y), Math.Max(1, X(x + w) - X(x)), Math.Max(1, Y(y + h) - Y(y)));
            if (tools.IsRouting && tools.RouteAnchor is { } anchor)
            {
                var picker = tools.TilePicker;
                var color = !tools.ShowWires ? Color.White : picker.RedWireActive ? Color.Red :
                    picker.BlueWireActive ? Color.DodgerBlue : picker.GreenWireActive ? Color.Lime : Color.Yellow;
                foreach (var point in tools.CalculateRoute(new(cx, cy)))
                    if (point.X >= x0 && point.X < x1 && point.Y >= y0 && point.Y < y1)
                        batch.Draw(pixel, Destination(point.X, point.Y, 1, 1), color * .55f);
                Box(anchor.X, anchor.Y, 1, 1, color);
                Box(cx, cy, 1, 1, Color.White);
            }
            else if (tools.ActiveToolName == "Sprite2" && doc.Inspection.Sprites?.SelectedStyle is { } sprite)
            {
                var browser = doc.Inspection.Sprites;
                var tile = browser.Tile(sprite.Tile) ?? WorldConfiguration.GetTileProperties(sprite.Tile);
                int biome = browser.SelectedBiomeIndex;
                var special = SpritePreviews.SpecialSource(sprite, tile, browser.AutoBiome ? -1 : biome, world, cx, cy);
                if (special is { } source)
                {
                    var texture = source.Kind switch
                    {
                        PreviewTextureType.Tree => textures.GetTree(source.Id),
                        PreviewTextureType.TreeTops => textures.GetTreeTops(source.Id),
                        PreviewTextureType.TreeBranch => textures.GetTreeBranches(source.Id),
                        PreviewTextureType.Item => textures.GetItem(source.Id),
                        _ => textures.GetTile(sprite.Tile)
                    };
                    var crop = source.Rect;
                    var src = Rectangle.Intersect(texture.Bounds, new Rectangle(crop.X, crop.Y, crop.Width, crop.Height));
                    if (texture != textures.DefaultTexture && !src.IsEmpty)
                    {
                        var position = new Vector2((cx - left + source.OffsetX / 16f) * zoom,
                            (cy - top + source.OffsetY / 16f) * zoom);
                        batch.Draw(texture, position, src, Color.White * .8f, 0, Vector2.Zero, zoom / 16f, SpriteEffects.None, 0);
                    }
                }
                else if (sprite.Tile is 597 or 617 && sprite.SizeTiles is { X: 3, Y: 4 })
                {
                    var uv = TileProperty.GetRenderUV(sprite.Tile, sprite.UV.X, sprite.UV.Y);
                    var texture = textures.GetLayeredPreview(sprite.Tile, uv.X, uv.Y);
                    if (texture != textures.DefaultTexture)
                        batch.Draw(texture, Destination(cx, cy, 3, 4), Color.White * .8f);
                }
                else if (SpritePreviews.Dropper(sprite.Tile) is int gore)
                {
                    var texture = textures.GetGore(gore);
                    var src = new Rectangle(0, 80, 16, 16);
                    if (texture.Bounds.Contains(src))
                        batch.Draw(texture, Destination(cx, cy, 1, 1), src, Color.White * .8f);
                }
                else
                {
                    var texture = textures.GetTile(sprite.Tile);
                    var (crop, grid) = SpritePreviews.Cells(sprite, tile, biome, browser.RowHeights(sprite.Tile));
                    int sourceY = crop.Y;
                    for (int sy = 0; sy < grid.Rows && texture != textures.DefaultTexture; sy++)
                    {
                        int h = grid.Heights?[sy] ?? tile.TextureGrid.Y;
                        for (int sx = 0; sx < grid.Columns; sx++)
                        {
                            var src = new Rectangle(crop.X + sx * sprite.SizePixelsInterval.X, sourceY, tile.TextureGrid.X, h);
                            if (texture.Bounds.Contains(src))
                                batch.Draw(texture, Destination(cx + sx, cy + sy, 1, 1), src, Color.White * .8f);
                        }
                        sourceY += h + grid.GapY;
                    }
                }
                Box(cx, cy, sprite.SizeTiles.X, sprite.SizeTiles.Y, Color.White);
            }
            else if (tools.ShowBrush && !doc.Layers.HighQualityBrushPreview)
            {
                var brush = tools.Brush;
                Box(cx - brush.Width / 2, cy - brush.Height / 2, brush.Width, brush.Height,
                    tools.TilePicker.IsEraser ? Color.OrangeRed : Color.White);
            }
            else if (tools.ShowBrush && textures.BrushMask(tools.Brush) is { Mask: { } mask, Offset: var offset })
            {
                var tint = tools.TilePicker.IsEraser ? Color.OrangeRed : Color.White;
                int leftTile = cx + offset.X, topTile = cy + offset.Y;
                if (doc.Selection.IsActive)
                {
                    foreach (var (x, y, width) in doc.Selection.Region.Runs(new(leftTile, topTile, mask.Width, mask.Height)))
                        batch.Draw(mask, Destination(x, y, width, 1), new Rectangle(x - leftTile, y - topTile, width, 1), tint * .4f);
                }
                else batch.Draw(mask, Destination(leftTile, topTile, mask.Width, mask.Height), tint * .4f);
                Box(cx, cy, 1, 1, tint);
            }
            else Box(cx, cy, 1, 1, Color.White, true);
        }
    }

    private static void DrawGrid(SpriteBatch batch, Texture2D grid, LayerSettings settings, float left, float top,
        float zoom, int x0, int y0, int x1, int y1)
    {
        if (x0 >= x1 || y0 >= y1) return;
        int sx = WorldGrid.ClampSpacing(settings.GridSpacingX), sy = WorldGrid.ClampSpacing(settings.GridSpacingY);
        int ox = WorldGrid.ClampOffset(settings.GridOffsetX), oy = WorldGrid.ClampOffset(settings.GridOffsetY);
        int X(int x) => 1 + (int)((x - left) * zoom);
        int Y(int y) => 1 + (int)((y - top) * zoom);
        const int unit = 16, repeat = WorldGrid.TextureTiles;
        if (sx == 1 && sy == 1)
        {
            for (int x = WorldGrid.TextureRepeatStart(x0, ox); x < x1; x += repeat)
            for (int y = WorldGrid.TextureRepeatStart(y0, oy); y < y1; y += repeat)
            {
                int l = Math.Max(x, x0), t = Math.Max(y, y0);
                int r = Math.Min(x + repeat, x1), b = Math.Min(y + repeat, y1);
                batch.Draw(grid, new Rectangle(X(l), Y(t), X(r) - X(l), Y(b) - Y(t)),
                    new Rectangle((l - x) * unit, (t - y) * unit, (r - l) * unit, (b - t) * unit), Color.White);
            }
            return;
        }

        // As in WPF, sample a whole number of dash periods without an accent crossing.
        const int strip = 3, minor = unit - 1, accent = WorldGrid.AccentInterval * unit - 1;
        int thickness = Math.Max(1, (int)(zoom / unit));
        for (int x = WorldGrid.FirstLineAtOrAfter(x0 + 1, sx, ox); x <= x1; x += sx)
        {
            int column = WorldGrid.IsAccent(x, sx, ox) ? accent : minor;
            for (int y = y0; y < y1; y += strip)
            {
                int b = Math.Min(y + strip, y1);
                batch.Draw(grid, new Rectangle(X(x) - thickness, Y(y), thickness, Y(b) - Y(y)),
                    new Rectangle(column, 0, 1, (b - y) * unit), Color.White);
            }
        }
        for (int y = WorldGrid.FirstLineAtOrAfter(y0 + 1, sy, oy); y <= y1; y += sy)
        {
            int row = WorldGrid.IsAccent(y, sy, oy) ? accent : minor;
            for (int x = x0; x < x1; x += strip)
            {
                int r = Math.Min(x + strip, x1);
                batch.Draw(grid, new Rectangle(X(x), Y(y) - thickness, X(r) - X(x), thickness),
                    new Rectangle(0, row, (r - x) * unit, 1), Color.White);
            }
        }
    }
}
