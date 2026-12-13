using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using TEdit5.Services;

namespace TEdit5.Tests.Inspect;

public class TilePreviewTests
{
    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments(21, 0, 2, 2)]   // Chest
    [Arguments(21, 36, 2, 2)]  // Gold chest
    [Arguments(467, 0, 2, 2)]  // Second chest sheet
    [Arguments(55, 0, 2, 2)]   // Sign
    [Arguments(88, 0, 3, 2)]   // Dresser
    public async Task SpecialTileIconsJoinTheOriginalCellsWithoutSheetGaps(int tile, int u, int columns, int rows)
    {
        using var sheet = SpritePreviews.Load(tile);
        using var icon = await SpritePreviews.PreviewAsync("Tile", tile, u, 0, default);
        await Assert.That(sheet).IsNotNull();
        await Assert.That(icon).IsNotNull();
        await Assert.That(icon!.PixelSize).IsEqualTo(new PixelSize(columns * 16, rows * 16));
        for (int y = 0; y < rows; y++)
        for (int x = 0; x < columns; x++)
        {
            var expected = Cell(sheet!, u + x * 18, y * 18);
            Cell(icon, x * 16, y * 16).ShouldBe(expected);
        }
    }

    private static byte[] Cell(Bitmap bitmap, int x, int y)
    {
        var pixels = new byte[16 * 16 * 4];
        var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try { bitmap.CopyPixels(new PixelRect(x, y, 16, 16), handle.AddrOfPinnedObject(), pixels.Length, 16 * 4); }
        finally { handle.Free(); }
        return pixels;
    }
}
