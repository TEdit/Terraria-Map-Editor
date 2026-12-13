using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using TEdit.Editor;
using TEdit.Geometry;
using TEdit.Terraria;
using TEdit.Terraria.Objects;
using TEdit5.ViewModels;

namespace TEdit5.Services.Plugins;

internal static class PluginEdits
{
    // Keep world mutations and undo on the same thread as the editor. Yield between
    // batches so cancellation, window composition and the busy indicator stay live.
    private sealed class Batch(CancellationToken token)
    {
        private readonly Stopwatch _timer = Stopwatch.StartNew();

        public async ValueTask CheckAsync()
        {
            token.ThrowIfCancellationRequested();
            if (_timer.ElapsedMilliseconds < 16) return;
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            token.ThrowIfCancellationRequested();
            _timer.Restart();
        }
    }

    public static async Task ApplyAsync(DocumentViewModel doc, string label,
        Func<DocumentViewModel, CancellationToken, Task> edit, CancellationToken token)
    {
        var undo = doc.UndoManager;
        try
        {
            token.ThrowIfCancellationRequested();
            await edit(doc, token);
            token.ThrowIfCancellationRequested();
            undo.SaveUndo(label);
        }
        catch
        {
            // Do not leave a partial operation in the next brush stroke's buffer.
            await undo.RollbackPendingAsync();
            throw;
        }
        finally
        {
            doc.NotifyRegion(0, 0, doc.World.TilesHigh, doc.World.TilesWide);
        }
    }

    private static short Unlocked(short u) => u switch
    {
        72 or 90 or 144 or 162 => (short)(u - 36),
        828 or 846 or 864 or 882 or 900 or 918 or 936 or 954 or 972 or 990 => (short)(u - 180),
        _ => u
    };

    public static async Task RemoveChestsAsync(DocumentViewModel doc, bool unlockedOnly, CancellationToken token)
    {
        var world = doc.World;
        var batch = new Batch(token);
        foreach (var chest in world.Chests.ToArray())
        {
            await batch.CheckAsync();
            for (int x = chest.X; x < chest.X + 2; x++)
            for (int y = chest.Y; y < chest.Y + 2; y++)
            {
                if (!world.ValidTileLocation(x, y)) continue;
                ref var tile = ref world.Tiles[x, y];
                if (!tile.IsActive || tile.Type != (int)TileType.Chest || (unlockedOnly && tile.U != Unlocked(tile.U))) continue;
                doc.UndoManager.SaveTile(x, y);
                tile.ClearTile();
            }
        }
    }

    public static async Task UnlockAsync(DocumentViewModel doc, CancellationToken token)
    {
        var world = doc.World;
        var batch = new Batch(token);
        for (int x = 0; x < world.TilesWide; x++)
        {
            await batch.CheckAsync();
            for (int y = 0; y < world.TilesHigh; y++)
            {
                ref var tile = ref world.Tiles[x, y];
                if (!tile.IsActive || tile.Type != (int)TileType.Chest) continue;
                short u = Unlocked(tile.U);
                if (u == tile.U) continue;
                doc.UndoManager.SaveTile(x, y);
                tile.U = u;
            }
        }
    }

    public static async Task SettleAsync(DocumentViewModel doc, CancellationToken token)
    {
        var world = doc.World;
        var batch = new Batch(token);
        for (int x = 0; x < world.TilesWide; x++)
        {
            await batch.CheckAsync();
            // A single bottom-up pass preserves the order of falling blocks.
            int destination = world.TilesHigh - 1;
            for (int y = destination; y > 0; y--)
            {
                ref var tile = ref world.Tiles[x, y];
                if (!tile.IsActive) continue;
                if (tile.Type is not (53 or 112 or 116 or 123 or 224 or 234))
                {
                    destination = y - 1;
                    continue;
                }
                if (destination != y)
                {
                    doc.UndoManager.SaveTile(x, destination);
                    doc.UndoManager.SaveTile(x, y);
                    ref var below = ref world.Tiles[x, destination];
                    below.Type = tile.Type;
                    below.IsActive = true;
                    tile.ClearTile();
                }
                destination--;
            }
        }
    }

    public static async Task CleanseAsync(DocumentViewModel doc, CancellationToken token)
    {
        if (!WorldConfiguration.MorphSettings.Biomes.TryGetValue("Purify", out var biome)) return;
        var morpher = MorphBiomeDataApplier.GetMorpher(biome);
        var options = doc.ToolSelection.Morph;
        var world = doc.World;
        var sheets = doc.Inspection.GetSprites(doc).AllSheets;
        var batch = new Batch(token);
        var replacements = biome.MorphTiles.Where(rule => rule.SpriteReplacement != null)
            .SelectMany(rule => rule.SourceIds).ToHashSet();
        for (int y = world.TilesHigh - 1; y > 0; y--)
        {
            await batch.CheckAsync();
            var level = MorphBiomeDataApplier.ComputeMorphLevel(world, y);
            for (int x = 0; x < world.TilesWide; x++)
            {
                ref var tile = ref world.Tiles[x, y];
                if (!(tile.IsActive && (morpher.ContainsTile(tile.Type) ||
                    (options.EnableMoss && WorldConfiguration.MorphSettings.IsMoss(tile.Type)))) &&
                    !(tile.Wall != 0 && morpher.ContainsWall(tile.Wall))) continue;

                // Sprite replacement writes through the world array, including its own
                // anchor. Ordinary single-tile conversions can be staged on a copy.
                bool sprite = tile.IsActive && options.EnableSprites && options.EnableDecoSprites && replacements.Contains(tile.Type);
                if (sprite) doc.UndoManager.SaveTile(x, y);
                var next = tile;
                ref var source = ref (sprite ? ref tile : ref next);
                morpher.ApplyMorph(options, world, ref source, level, new Vector2Int32(x, y),
                    undo: doc.UndoManager, sheets: sheets);
                if (sprite || next == tile) continue;
                doc.UndoManager.SaveTile(x, y);
                tile = next;
            }
        }
    }

    internal static (int Width, int Height, int BottomOffset) SpriteLayout(SpriteSheet sprite)
    {
        int width = sprite.SizeTexture.Width, height = sprite.SizeTexture.Height;
        if (sprite.IsAnimated && sprite.SizeTiles is { Length: > 0 })
        {
            width = sprite.SizeTiles[0].X;
            height = sprite.SizeTiles[0].Y;
        }
        else
        {
            if ((width <= 0 || height <= 0) && AppTextures.IsAvailable && sprite.Tile < WorldConfiguration.TileCount)
            {
                using var texture = AppTextures.Open($"Tiles_{sprite.Tile}");
                width = texture?.Width ?? 0;
                height = texture?.Height ?? 0;
            }
            width /= sprite.SizePixelsInterval.Width;
            height /= sprite.SizePixelsInterval.Height;
        }

        // Match WPF's animated frame stride and wrap check. Without Terraria
        // textures we can still lay out complete styles from the frame metadata.
        int maxY = 0, right = 0, bottom = 0;
        foreach (var style in sprite.Styles)
        {
            var offset = style.UV / style.SizePixelsInterval;
            maxY = Math.Max(maxY, offset.Y);
            right = Math.Max(right, offset.X + style.SizeTiles.X);
            bottom = Math.Max(bottom, offset.Y + style.SizeTiles.Y);
        }
        return (width > 0 ? width : right, height > 0 ? height : bottom, maxY);
    }

    public static async Task GenerateSpritesAsync(DocumentViewModel doc, CancellationToken token)
    {
        var world = doc.World;
        var all = new Selection();
        var batch = new Batch(token);
        int x = 0, y = 0, columnWidth = 0;
        // The browser builds sheets from frame metadata, even without an installation.
        // Ignore active search filters and selections just like the WPF plugin.
        foreach (var sprite in doc.Inspection.GetSprites(doc).AllSheets)
        {
            await batch.CheckAsync();
            if (sprite.SizePixelsInterval.Width <= 0 || sprite.SizePixelsInterval.Height <= 0) continue;
            var (width, height, bottomOffset) = SpriteLayout(sprite);
            if (y + height + bottomOffset >= world.TilesHigh)
            {
                x += columnWidth;
                y = columnWidth = 0;
            }
            if (x >= world.TilesWide) break;
            columnWidth = Math.Max(columnWidth, width);
            foreach (var style in sprite.Styles)
            {
                var position = style.UV / style.SizePixelsInterval;
                SpritePlacer.TryPlace(style, x + position.X, y + position.Y, world, all, doc.TilePicker, doc.UndoManager);
            }
            y += height;
        }
    }
}
