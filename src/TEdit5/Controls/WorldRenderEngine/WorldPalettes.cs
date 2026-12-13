using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Xml;
using Avalonia.Threading;
using TEdit.Common;
using TEdit.Render;
using TEdit.Terraria;
using TEdit.Terraria.Objects;
using TEdit.ViewModel;
using TEdit5.Services;

namespace TEdit5.Controls.WorldRenderEngine;

// Keep derived colors separate from the editable game metadata. Publish a complete
// palette at once so the minimap never samples a partially updated color table.
internal static class WorldPalettes
{
    private static readonly Dictionary<PixelMapColorMode, Task<PixelMap.Palette?>> Jobs = [];
    public static event Action? Changed;

    static WorldPalettes()
    {
        AppTextures.Changed += () =>
        {
            Jobs.Clear();
            Changed?.Invoke();
        };
    }

    public static PixelMap.Palette? Get(PixelMapColorMode mode)
    {
        var job = GetAsync(mode);
        return job.IsCompletedSuccessfully ? job.Result : null;
    }

    internal static Task<PixelMap.Palette?> GetAsync(PixelMapColorMode mode)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (mode == PixelMapColorMode.Default) return Task.FromResult<PixelMap.Palette?>(null);
        if (!Jobs.TryGetValue(mode, out var job))
        {
            var tiles = WorldConfiguration.TileProperties.Select(t =>
                new TileProperty { Id = t.Id, Color = t.Color, IsFramed = t.IsFramed }).ToArray();
            var walls = WorldConfiguration.WallProperties.Select(w =>
                new WallProperty { Id = w.Id, Color = w.Color }).ToArray();
            var paints = WorldConfiguration.PaintProperties.ToArray();
            int generation = AppTextures.Generation;
            job = Task.Run<PixelMap.Palette?>(() =>
            {
                try
                {
                    if (mode == PixelMapColorMode.Minimap) ReadMapColors(tiles, walls);
                    else if (AppTextures.IsAvailable)
                    {
                        foreach (var tile in tiles)
                        {
                            if (generation != AppTextures.Generation) return null;
                            if ((uint)tile.Id < WorldConfiguration.TileCount && !tile.IsFramed &&
                                Sample($"Tiles_{tile.Id}", 18) is { } color)
                                tile.Color = color;
                        }
                        foreach (var wall in walls)
                        {
                            if (generation != AppTextures.Generation) return null;
                            if (wall.Id > 0 && wall.Id < WorldConfiguration.WallCount &&
                                Sample($"Wall_{wall.Id}", 44) is { } color)
                                wall.Color = color;
                        }
                    }
                    return new PixelMap.Palette(tiles, walls, paints);
                }
                catch (Exception ex)
                {
                    Trace.TraceWarning(ex.ToString());
                    return null;
                }
            });
            Jobs.Add(mode, job);
            Publish(job, generation);
        }
        return job;
    }

    private static async void Publish(Task<PixelMap.Palette?> job, int generation)
    {
        if (await job != null && generation == AppTextures.Generation)
            Dispatcher.UIThread.Post(() => Changed?.Invoke());
    }

    private static void ReadMapColors(TileProperty[] tiles, WallProperty[] walls)
    {
        using var xml = XmlReader.Create(Path.Combine(AppContext.BaseDirectory, "MapColors.xml"));
        while (xml.Read())
        {
            if (xml.NodeType != XmlNodeType.Element || xml.Name is not ("Tile" or "Wall") ||
                xml["Paint"] != "0" || xml["SubID"] is not (null or "0") ||
                !int.TryParse(xml["Id"], out int id) || id < 0 || xml["Color"] is not { Length: 9 } hex ||
                !uint.TryParse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint argb)) continue;
            var color = TEditColor.FromNonPremultiplied((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb, (byte)(argb >> 24));
            if (xml.Name == "Tile" && id < tiles.Length) tiles[id].Color = color;
            if (xml.Name == "Wall" && id < walls.Length) walls[id].Color = color;
        }
    }

    // WPF averages distinct nontransparent colors in the representative 16x16 frame.
    internal static TEditColor? Sample(string key, int offset)
    {
        using var sheet = AppTextures.Open(key);
        if (sheet == null || sheet.Width < offset + 16 || sheet.Height < offset + 16) return null;
        var pixels = MemoryMarshal.Cast<byte, uint>(sheet.Pixels.AsSpan(0, sheet.ByteCount));
        var seen = new HashSet<uint>();
        int r = 0, g = 0, b = 0;
        for (int y = offset; y < offset + 16; y++)
        for (int x = offset; x < offset + 16; x++)
        {
            uint c = pixels[y * sheet.Width + x];
            if (c == 0 || !seen.Add(c)) continue;
            r += (byte)c;
            g += (byte)(c >> 8);
            b += (byte)(c >> 16);
        }
        int n = seen.Count;
        return n == 0 ? null : new TEditColor(r / n, g / n, b / n, 255);
    }
}
