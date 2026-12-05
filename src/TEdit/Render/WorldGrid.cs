using System;

namespace TEdit.Render;

/// <summary>
/// World-tile geometry for the editor grid overlay.
/// </summary>
/// <remarks>
/// A grid line sits on tile boundary <c>x</c> (between tiles <c>x - 1</c> and <c>x</c>) when
/// <c>(x - offset)</c> is a multiple of the spacing. Lines are counted from the world origin, so they
/// stay put while the view pans or a capture crops the world. Every <see cref="AccentInterval"/>-th line,
/// counted from the offset, is drawn solid; the rest are dashed. With the defaults this reproduces
/// <c>Images/Overlays/grid.png</c>, which draws a dashed line on every tile boundary and a solid line on
/// every fourth.
/// </remarks>
public static class WorldGrid
{
    public const int DefaultSpacing = 1;
    public const int MinSpacing = 1;
    public const int MaxSpacing = 256;

    public const int DefaultOffset = 0;
    public const int MinOffset = -(MaxSpacing - 1);
    public const int MaxOffset = MaxSpacing - 1;

    /// <summary>Every this many grid lines, counted from the offset, the line is solid.</summary>
    public const int AccentInterval = 4;

    /// <summary>Tiles covered by one repeat of the grid texture (256 px at 16 px per tile).</summary>
    public const int TextureTiles = 16;

    public static int ClampSpacing(int spacing) => Math.Clamp(spacing, MinSpacing, MaxSpacing);

    public static int ClampOffset(int offset) => Math.Clamp(offset, MinOffset, MaxOffset);

    /// <summary>The smallest grid line at or after <paramref name="boundary"/>.</summary>
    public static int FirstLineAtOrAfter(int boundary, int spacing, int offset) =>
        boundary + FloorMod(offset - boundary, spacing);

    /// <summary>Whether grid line <paramref name="line"/> is drawn solid.</summary>
    public static bool IsAccent(int line, int spacing, int offset) =>
        FloorMod(FloorDiv(line - offset, spacing), AccentInterval) == 0;

    /// <summary>
    /// The tile where the grid texture repeat covering <paramref name="tile"/> starts. Repeats start on
    /// tiles congruent to the offset, so the texture's solid lines land on accent lines.
    /// </summary>
    public static int TextureRepeatStart(int tile, int offset) =>
        tile - FloorMod(tile - offset, TextureTiles);

    private static int FloorMod(int value, int divisor)
    {
        int r = value % divisor;
        return r < 0 ? r + divisor : r;
    }

    private static int FloorDiv(int value, int divisor) =>
        (value - FloorMod(value, divisor)) / divisor;
}
