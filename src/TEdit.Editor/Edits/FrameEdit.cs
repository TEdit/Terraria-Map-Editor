using System.Collections.Generic;
using TEdit.Geometry;
using TEdit.Terraria;

using TEdit.Editor.Session;

namespace TEdit.Editor.Edits;

/// <summary>Stage a transform against the original selection so Cancel and Restore never write tiles.</summary>
public sealed class FrameEdit(EditorSession document)
{
    private readonly RectangleInt32 _area = document.Selection.SelectionArea;
    private readonly SelectionRegion? _shape = document.Selection.Shape;
    private readonly World _world = document.World;
    private bool _absolute;
    private short _u, _v;

    public void Set(short u, short v) => (_absolute, _u, _v) = (true, u, v);
    public void Restore() => (_absolute, _u, _v) = (false, 0, 0);

    public void Move(int u, int v)
    {
        _u = unchecked((short)(_u + u));
        _v = unchecked((short)(_v + v));
    }

    private (short U, short V) Transform(in Tile tile) => _absolute
        ? (_u, _v) : (unchecked((short)(tile.U + _u)), unchecked((short)(tile.V + _v)));

    // Store one index per displayed row. Only materialize strings for visible ListBox items.
    public List<int> GetRows()
    {
        List<int> rows = [];
        for (int x = _area.Left; x < _area.Right; x++)
        for (int y = _area.Top; y < _area.Bottom; y++)
            if (_shape?.Contains(x, y) != false && _world.Tiles[x, y].Type > 0) rows.Add(x * _world.TilesHigh + y);
        return rows;
    }

    public (short U, short V) Preview(int index) =>
        Transform(_world.Tiles[index / _world.TilesHigh, index % _world.TilesHigh]);

    public void Apply()
    {
        if (!_absolute && _u == 0 && _v == 0) return;
        using var operation = document.EnterMutation();
        bool changed = false;
        for (int x = _area.Left; x < _area.Right; x++)
        for (int y = _area.Top; y < _area.Bottom; y++)
        {
            if (_shape?.Contains(x, y) == false) continue;
            ref var tile = ref _world.Tiles[x, y];
            var next = Transform(tile);
            if (next == (tile.U, tile.V)) continue;
            document.UndoManager.SaveTile(x, y);
            (tile.U, tile.V) = next;
            changed = true;
        }
        if (!changed) return;
        document.UndoManager.SaveUndo(EditorText.Get("history_edit_frames"));
        document.NotifyRegion(_area.X, _area.Y, _area.Height, _area.Width);
    }
}
