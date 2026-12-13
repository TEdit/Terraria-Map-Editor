using TEdit.Render;
using TEdit.Terraria.Objects;
using TEdit.ViewModel;

namespace TEdit.Terraria.Editor;

public static class SpritePlacer
{
    public static void Place(this SpriteItem sprite, int x, int y, WorldViewModel wvm)
    {
        if (!TEdit.Editor.SpritePlacer.TryPlace(sprite, x, y, wvm.CurrentWorld, wvm.Selection,
            wvm.TilePicker, wvm.UndoManager)) return;

        for (int tx = x; tx < x + sprite.SizeTiles.X; tx++)
        for (int ty = y; ty < y + sprite.SizeTiles.Y; ty++)
            wvm.UpdateRenderPixel(tx, ty);
        BlendRules.ResetUVCache(wvm, x, y, sprite.SizeTiles.X, sprite.SizeTiles.Y);
    }

    public static void Place(this SpriteItem sprite, int x, int y, ITileData world) =>
        TEdit.Editor.SpritePlacer.Place(sprite, x, y, world);
}
