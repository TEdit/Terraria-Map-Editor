#if DEBUG
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using SkiaSharp;
using TEdit.Terraria;

namespace TEdit5.Services.Plugins;

internal static class TextureExport
{
    private static IEnumerable<(string Key, string Name)> Sheets()
    {
        for (int id = 0; id <= WorldConfiguration.MaxNpcID; id++)
            yield return ($"NPC_{id}", $"NPC_{id}");
        foreach (var wall in WorldConfiguration.WallProperties)
            if (wall.Id > 0) yield return ($"Wall_{wall.Id}", $"Wall_{wall.Id}");
        foreach (var tile in WorldConfiguration.TileProperties)
            if (tile.Id >= 0) yield return ($"Tiles_{tile.Id}", $"Tile_{tile.Id}");
        for (int id = 0; id <= 30; id++)
        {
            yield return ($"Tree_Tops_{id}", $"Tree_Tops_{id}");
            yield return ($"Tree_Branches_{id}", $"Tree_Branches_{id}");
        }
        for (int id = 0; id <= 350; id++) yield return ($"Background_{id}", $"Background_{id}");
        for (int id = 0; id <= 10; id++) yield return ($"Backgrounds/Underworld {id}", $"Underworld_{id}");
        for (int id = 0; id <= 14; id++) yield return ($"Liquid_{id}", $"Liquid_{id}");
    }

    public static int Write(string folder, CancellationToken token)
    {
        Directory.CreateDirectory(folder);
        int count = 0;
        foreach (var (key, name) in Sheets())
        {
            token.ThrowIfCancellationRequested();
            using var sheet = AppTextures.Open(key);
            if (sheet == null) continue;
            using var bitmap = new SKBitmap(sheet.Width, sheet.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
            Marshal.Copy(sheet.Pixels, 0, bitmap.GetPixels(), sheet.ByteCount);
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            using var file = File.Create(Path.Combine(folder, name + ".png"));
            data.SaveTo(file);
            count++;
        }
        return count;
    }
}
#endif
