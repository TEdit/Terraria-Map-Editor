using System.Collections.Generic;
using TEdit.Terraria.TModLoader;

namespace TEdit.ViewModel;

/// <summary>Layout in pixels for a tile's style grid in both desktop editors.</summary>
public readonly record struct SpriteFrameGrid(short GridX, short GridY, short GapX, short GapY,
    short SizeX, short SizeY, bool Animated)
{
    public IEnumerable<EditableFrame> Generate(int width, int height, short[]? rowHeights = null)
    {
        if (GridX < 1 || GridY < 1 || GapX < 0 || GapY < 0 || SizeX < 1 || SizeY < 1)
            yield break;
        int strideX = (GridX + GapX) * SizeX;
        int strideY = rowHeights?.Length == SizeY
            ? TmodTextureExtractor.ComputeStrideFromCoordinateHeights(rowHeights, GapY)
            : (GridY + GapY) * SizeY;
        if (strideY <= GapY) yield break;
        int frameWidth = strideX - GapX;
        int frameHeight = strideY - GapY;
        // Animated sheets stack animation frames vertically below the first row of styles.
        int maxY = Animated ? frameHeight : height + GapY;
        int index = 0;
        for (int y = 0; y <= maxY - frameHeight; y += strideY)
        for (int x = 0; x <= width + GapX - frameWidth; x += strideX)
        {
            yield return new EditableFrame
            {
                // Overrides persist the same invariant frame names as the WPF editor.
                Name = $"Frame {index++}",
                UvX = (short)x, UvY = (short)y, SizeX = SizeX, SizeY = SizeY,
                PixelX = x, PixelY = y, PixelWidth = frameWidth, PixelHeight = frameHeight
            };
        }
    }
}
