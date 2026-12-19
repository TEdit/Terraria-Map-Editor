using TEdit.Editor;
using TEdit.Geometry;
using TEdit.Editor.Session;
using TEdit.Terraria.Objects;

namespace TEdit.Editor.Interaction;

public sealed class SpriteTool() : StrokeTool(EditorText.Get("tool_sprite2_title"))
{
    private SpriteItem? _style;

    protected override void OnTile(EditorSession doc, Vector2Int32 tile, bool left, bool right, bool start)
    {
        if (start) _style = doc.Sprites.SelectedStyle;
        if (_style == null) return;
        if (_style.SizeTiles.X == 1 && _style.SizeTiles.Y == 1)
            base.OnTile(doc, tile, left, right, start);
        else if (start && left)
            Place(doc, tile, _style);
    }

    protected override void Apply(WorldEditor editor, Vector2Int32 from, Vector2Int32 to)
    {
        if (Document is not { } doc || _style == null) return;
        foreach (var p in Shape.DrawLineTool(from, to))
        {
            if (!doc.World.ValidTileLocation(p)) continue;
            int index = p.X + p.Y * doc.World.TilesWide;
            if (editor._checkTiles[index] == editor._checkTileGeneration) continue;
            editor._checkTiles[index] = editor._checkTileGeneration;
            Place(doc, p, _style);
        }
    }

    private static void Place(EditorSession doc, Vector2Int32 p, SpriteItem style)
    {
        if (SpritePlacer.TryPlace(style, p.X, p.Y, doc.World, doc.Selection, doc.TilePicker, doc.UndoManager))
            doc.NotifyRegion(p.X, p.Y, style.SizeTiles.Y, style.SizeTiles.X);
    }
}
