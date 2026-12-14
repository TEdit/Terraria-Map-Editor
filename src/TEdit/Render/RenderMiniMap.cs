using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TEdit.Terraria;
using TEdit.ViewModel;

namespace TEdit.Render;

public class RenderMiniMap
{
    public static int Resolution { get; set; } = 20;

    public static WriteableBitmap Render(World w, bool useFilter = false, bool showBackground = false,
        int targetWidth = 300, int targetHeight = 100)
    {
        // scale the minimap to fit within the target dimensions
        var maxX = (int)Math.Ceiling(w.TilesWide / (double)targetWidth);
        var maxY = (int)Math.Ceiling(w.TilesHigh / (double)targetHeight);

        Resolution = Math.Max(maxX, maxY);

        WriteableBitmap bmp = new WriteableBitmap(w.TilesWide / Resolution, w.TilesHigh / Resolution, 96, 96, PixelFormats.Bgra32, null);

        // OPTION: This can simply be combined with 'UpdateMinimap'.
        if (useFilter)
            UpdateMinimapUsingFilter(w, ref bmp);
        else
            UpdateMinimap(w, ref bmp, showBackground);

        return bmp;
    }

    // Explorer can preview a different-sized world while an editor minimap is alive.
    internal static WriteableBitmap RenderPreview(World world)
    {
        int resolution = Math.Max((world.TilesWide + 599) / 600, (world.TilesHigh + 199) / 200);
        var bitmap = new WriteableBitmap(Math.Max(1, world.TilesWide / resolution),
            Math.Max(1, world.TilesHigh / resolution), 96, 96, PixelFormats.Bgra32, null);
        DrawMinimap(world, bitmap, true, resolution, PixelMap.CreatePreviewPalette(world));
        return bitmap;
    }

    /// <summary>
    /// Returns the background color for a given world Y coordinate based on depth zone.
    /// </summary>
    private static Microsoft.Xna.Framework.Color GetBackgroundColor(World w, int worldY)
    {
        var globalColors = WorldConfiguration.GlobalColors;

        string key;
        if (worldY < 80)
            key = "Space";
        else if (worldY > w.TilesHigh - 192)
            key = "Hell";
        else if (worldY > w.RockLevel)
            key = "Rock";
        else if (worldY > w.GroundLevel)
            key = "Earth";
        else
            key = "Sky";

        if (globalColors.TryGetValue(key, out var zoneColor))
            return new Microsoft.Xna.Framework.Color(zoneColor.R, zoneColor.G, zoneColor.B, zoneColor.A);

        return new Microsoft.Xna.Framework.Color(128, 128, 128, 255);
    }

    // Normal function.
    public static void UpdateMinimap(World w, ref WriteableBitmap bmp, bool showBackground = false) =>
        DrawMinimap(w, bmp, showBackground, Resolution, null);

    private static void DrawMinimap(World w, WriteableBitmap bmp, bool showBackground, int resolution, PixelMap.Palette palette)
    {
        bmp.Lock();
        unsafe
        {
            int pixelCount = bmp.PixelHeight * bmp.PixelWidth;
            var pixels = (int*)bmp.BackBuffer;

            for (int i = 0; i < pixelCount; i++)
            {
                int x = i % bmp.PixelWidth;
                int y = i / bmp.PixelWidth;

                int worldX = x * resolution;
                int worldY = y * resolution;

                var bgColor = showBackground
                    ? GetBackgroundColor(w, worldY)
                    : Microsoft.Xna.Framework.Color.Transparent;

                var tileColor = PixelMap.GetTileColor(w.Tiles[worldX, worldY], bgColor, palette: palette);

                if (showBackground && tileColor.A < 255)
                {
                    // Alpha-blend tile color onto the zone background
                    tileColor = bgColor.AlphaBlend(tileColor);
                }

                pixels[i] = XnaColorToWindowsInt(tileColor);
            }
        }
        bmp.AddDirtyRect(new Int32Rect(0, 0, bmp.PixelWidth, bmp.PixelHeight));
        bmp.Unlock();
    }
    internal static Func<int[]> CaptureMinimap(World world, WriteableBitmap bitmap, bool showBackground)
    {
        int width = bitmap.PixelWidth;
        int height = bitmap.PixelHeight;
        int resolution = Resolution;
        var samples = new Tile[width * height];
        var backgrounds = new Microsoft.Xna.Framework.Color[height];
        var palette = new PixelMap.Palette(WorldConfiguration.TileProperties.ToArray(),
            WorldConfiguration.WallProperties.ToArray(), WorldConfiguration.PaintProperties.ToArray());

        for (int y = 0; y < height; y++)
        {
            int worldY = y * resolution;
            backgrounds[y] = showBackground ? GetBackgroundColor(world, worldY) : Microsoft.Xna.Framework.Color.Transparent;
            for (int x = 0; x < width; x++)
                samples[y * width + x] = world.Tiles[x * resolution, worldY];
        }

        return () =>
        {
            var pixels = new int[samples.Length];
            for (int i = 0; i < samples.Length; i++)
            {
                var background = backgrounds[i / width];
                var color = PixelMap.GetTileColor(samples[i], background, palette: palette);
                if (showBackground && color.A < 255)
                    color = background.AlphaBlend(color);
                pixels[i] = XnaColorToWindowsInt(color);
            }
            return pixels;
        };
    }

    internal static bool TryApplyMinimap(WriteableBitmap bitmap, int[] pixels)
    {
        if (!bitmap.TryLock(new Duration(TimeSpan.Zero))) return false;
        try
        {
            bitmap.WritePixels(new Int32Rect(0, 0, bitmap.PixelWidth, bitmap.PixelHeight), pixels,
                bitmap.PixelWidth * sizeof(int), 0);
            return true;
        }
        finally
        {
            bitmap.Unlock();
        }
    }

    public static void UpdateMinimapUsingFilter(World w, ref WriteableBitmap bmp)
    {
        bmp.Lock();
        unsafe
        {
            int pixelCount = bmp.PixelHeight * bmp.PixelWidth;
            var pixels = (int*)bmp.BackBuffer;

            for (int i = 0; i < pixelCount; i++)
            {
                int x = i % bmp.PixelWidth;
                int y = i / bmp.PixelWidth;

                int worldX = x * Resolution;
                int worldY = y * Resolution;

                // Define defualt bools.
                Microsoft.Xna.Framework.Color curBgColor = Microsoft.Xna.Framework.Color.Transparent;

                bool showWalls      = true;
                bool showTiles      = true;
                bool showLiquids    = true;
                bool showRedWire    = true;
                bool showBlueWire   = true;
                bool showGreenWire  = true;
                bool showYellowWire = true;

                bool wallDarken       = false;
                bool tileDarken       = false;
                bool liquidDarken     = false;
                bool redWireDarken    = false;
                bool blueWireDarken   = false;
                bool greenWireDarken  = false;
                bool yellowWireDarken = false;

                // Test the the filter for walls, tiles, liquids, and wires. 
                if (FilterManager.WallIsNotAllowed(w.Tiles[worldX, worldY].Wall))                                                       // Check if this wall is not in the list.
                    if (FilterManager.CurrentFilterMode == FilterManager.FilterMode.Hide) showWalls = false;                            // Hide walls not in list.
                    else if (FilterManager.CurrentFilterMode == FilterManager.FilterMode.Darken) wallDarken = true;               // Darken walls not in list.

                if (FilterManager.TileIsNotAllowed(w.Tiles[worldX, worldY].Type)                                                        // Since sprites are under the tile denomination, we combine them.
                    && FilterManager.SpriteIsNotAllowed(w.Tiles[worldX, worldY].Type))                                                  // Check if this block / sprite is not in the list.
                    if (FilterManager.CurrentFilterMode == FilterManager.FilterMode.Hide) showTiles = false;                            // Hide blocks not in list.
                    else if (FilterManager.CurrentFilterMode == FilterManager.FilterMode.Darken) tileDarken = true;               // Darken blocks not in list.

                if (FilterManager.LiquidIsNotAllowed(w.Tiles[worldX, worldY].LiquidType))                                               // Check if this liquid is not in the list.
                    if (FilterManager.CurrentFilterMode == FilterManager.FilterMode.Hide) showLiquids = false;                          // Hide liquids not in list.
                    else if (FilterManager.CurrentFilterMode == FilterManager.FilterMode.Darken) liquidDarken = true;             // Darken liquids not in list.

                // Use the HasWire bool to save on processing speed.
                if (w.Tiles[worldX, worldY].HasWire)
                {
                    if (w.Tiles[worldX, worldY].WireRed)                                                                                // Check if this tile contains a red wire.
                        if (FilterManager.WireIsNotAllowed(FilterManager.WireType.Red))                                                 // Check if this wire is not in the list.
                            if (FilterManager.CurrentFilterMode == FilterManager.FilterMode.Hide) showRedWire = false;                  // Hide wires not in list.
                            else if (FilterManager.CurrentFilterMode == FilterManager.FilterMode.Darken) redWireDarken = true;    // Darken wires not in list.

                    if (w.Tiles[worldX, worldY].WireBlue)                                                                               // Check if this tile contains a red wire.
                        if (FilterManager.WireIsNotAllowed(FilterManager.WireType.Blue))                                                // Check if this wire is not in the list.
                            if (FilterManager.CurrentFilterMode == FilterManager.FilterMode.Hide) showBlueWire = false;                 // Hide wires not in list.
                            else if (FilterManager.CurrentFilterMode == FilterManager.FilterMode.Darken) blueWireDarken = true;   // Darken wires not in list.

                    if (w.Tiles[worldX, worldY].WireGreen)                                                                              // Check if this tile contains a red wire.
                        if (FilterManager.WireIsNotAllowed(FilterManager.WireType.Green))                                               // Check if this wire is not in the list.
                            if (FilterManager.CurrentFilterMode == FilterManager.FilterMode.Hide) showGreenWire = false;                // Hide wires not in list.
                            else if (FilterManager.CurrentFilterMode == FilterManager.FilterMode.Darken) greenWireDarken = true;  // Darken wires not in list.

                    if (w.Tiles[worldX, worldY].WireYellow)                                                                             // Check if this tile contains a red wire.
                        if (FilterManager.WireIsNotAllowed(FilterManager.WireType.Yellow))                                              // Check if this wire is not in the list.
                            if (FilterManager.CurrentFilterMode == FilterManager.FilterMode.Hide) showYellowWire = false;               // Hide wires not in list.
                            else if (FilterManager.CurrentFilterMode == FilterManager.FilterMode.Darken) yellowWireDarken = true; // Darken wires not in list.
                }

                // Test the the filter for custom background (solid color) mode.
                if (FilterManager.CurrentBackgroundMode == FilterManager.BackgroundMode.Transparent)
                    curBgColor = Microsoft.Xna.Framework.Color.Transparent;
                else if (FilterManager.CurrentBackgroundMode == FilterManager.BackgroundMode.Custom)
                    curBgColor = FilterManager.BackgroundModeCustomColor;

                // Define the color based on the filter results.
                Microsoft.Xna.Framework.Color color = PixelMap.GetTileColor(w.Tiles[worldX, worldY], curBgColor, showWalls, showTiles, showLiquids, showRedWire, showBlueWire, showGreenWire, showYellowWire,
                        wallDarken: wallDarken, tileDarken: tileDarken, liquidDarken: liquidDarken,
                        redWireDarken: redWireDarken, blueWireDarken: blueWireDarken, greenWireDarken: greenWireDarken, yellowWireDarken: yellowWireDarken);

                // Set the pixel data.
                pixels[i] = XnaColorToWindowsInt(color);
            }
        }
        bmp.AddDirtyRect(new Int32Rect(0, 0, bmp.PixelWidth, bmp.PixelHeight));
        bmp.Unlock();
    }

    private static int XnaColorToWindowsInt(Microsoft.Xna.Framework.Color color)
    {
        byte a = color.A;
        byte b = color.B;
        byte g = color.G;
        byte r = color.R;

        int xnacolor = (a << 24)
      | ((byte)((r * a) >> 8) << 16)
      | ((byte)((g * a) >> 8) << 8)
      | ((byte)((b * a) >> 8));

        return xnacolor;
    }
}
