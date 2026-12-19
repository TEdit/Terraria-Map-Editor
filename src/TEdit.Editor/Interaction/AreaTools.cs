using System;
using System.Collections.Generic;
using System.Linq;
using TEdit.Editor;
using TEdit.Geometry;
using TEdit.Editor.Session;
using TEdit.Terraria;

namespace TEdit.Editor.Interaction;

public sealed class FillTool() : EditorTool(EditorText.Get("tool_fill_title"))
{
    protected override void OnTile(EditorSession doc, Vector2Int32 tile, bool left, bool right, bool start)
    {
        if (!start || !left) return;
        doc.WorldEditor.FloodFill(tile);
        doc.UndoManager.SaveUndo(Label);
    }
}

public abstract class AreaTool(string label) : StrokeTool(label)
{
    private readonly List<Vector2Int32> _stamp = [];
    private readonly List<Vector2Int32> _interior = [];
    private long _lastTick;
    private Vector2Int32 _lastSpray;
    private bool _spray;

    protected override void OnTile(EditorSession doc, Vector2Int32 tile, bool left, bool right, bool start)
    {
        if (start)
        {
            _spray = doc.WorldEditor.Brush.IsSpray && left && !doc.Tools.IsRouting &&
                Modifiers == ToolModifiers.None;
            _lastTick = doc.Tools.TickCount();
            _lastSpray = tile;
            if (_spray)
            {
                ResetLine();
                doc.WorldEditor.BeginOperation();
                Spray(doc.WorldEditor, tile);
                return;
            }
        }
        if (!_spray)
        {
            base.OnTile(doc, tile, left, right, start);
            return;
        }

        int interval = doc.WorldEditor.Brush.SprayTickMs;
        long now = doc.Tools.TickCount();
        int count = (int)Math.Min((now - _lastTick) / interval, 100);
        if (count == 0) return;
        var line = Shape.DrawLineTool(_lastSpray, tile).ToList();
        for (int i = 1; i <= count; i++)
            Spray(doc.WorldEditor, line[i * line.Count / (count + 1)]);
        _lastTick = now - (now - _lastTick) % interval;
        _lastSpray = tile;
    }

    private void Spray(WorldEditor editor, Vector2Int32 point)
    {
        editor.Brush.StampOffsets(point, _stamp);
        if (_stamp.Count == 0) return;
        int count = Math.Max(1, _stamp.Count * editor.Brush.SprayDensity / 100);
        for (int i = 0; i < count; i++)
        {
            int j = Document!.Tools.Random.Next(i, _stamp.Count);
            (_stamp[i], _stamp[j]) = (_stamp[j], _stamp[i]);
        }
        _stamp.RemoveRange(count, _stamp.Count - count);
        ApplyStamp(editor, _stamp, null);
    }

    protected override void Apply(WorldEditor editor, Vector2Int32 from, Vector2Int32 to)
    {
        var brush = editor.Brush;
        if (!brush.HasTransform && (brush.Shape == BrushShape.Square || brush.Width == 1 || brush.Height == 1))
        {
            // As in WPF, a single stamp can be hollow. A dragged rectangle
            // extends its leading edges without erasing the previous border.
            var size = new Vector2Int32(brush.Width, brush.Height);
            if (from == to)
            {
                _stamp.Clear();
                _stamp.AddRange(Fill.FillRectangleCentered(from, size));
                _interior.Clear();
                if (brush.IsOutline)
                    _interior.AddRange(Fill.FillRectangleCentered(from,
                        new(brush.Width - 2 * brush.Outline, brush.Height - 2 * brush.Outline)));
                ApplyStamp(editor, _stamp, brush.IsOutline ? _interior : null);
                return;
            }
            var previous = from;
            foreach (var point in Shape.DrawLineTool(from, to))
            {
                if (point == previous) continue;
                _stamp.Clear();
                _stamp.AddRange(Fill.FillRectangleVectorCenter(previous, point, size));
                ApplyStamp(editor, _stamp, null);
                previous = point;
            }
            return;
        }
        foreach (var point in Shape.DrawLineTool(from, to))
        {
            editor.Brush.StampOffsets(point, _stamp);
            if (editor.Brush.IsOutline) editor.Brush.StampInteriorOffsets(point, _interior);
            ApplyStamp(editor, _stamp, editor.Brush.IsOutline ? _interior : null);
        }
    }

    protected virtual void ApplyStamp(WorldEditor editor, List<Vector2Int32> area, List<Vector2Int32>? interior)
    {
        if (Document is not { } doc) return;
        foreach (var p in area)
        {
            if (!doc.World.ValidTileLocation(p) || !doc.Selection.IsValid(p)) continue;
            int index = p.X + p.Y * doc.World.TilesWide;
            if (editor._checkTiles[index] == editor._checkTileGeneration) continue;
            editor._checkTiles[index] = editor._checkTileGeneration;
            ApplyTile(doc, p);
        }
    }

    protected virtual void ApplyTile(EditorSession doc, Vector2Int32 tile) { }
}

public sealed class BrushTool() : AreaTool(EditorText.Get("tool_brush_title"))
{
    protected override void ApplyStamp(WorldEditor editor, List<Vector2Int32> area, List<Vector2Int32>? interior)
    {
        if (interior == null || Document is not { } doc)
        {
            editor.FillSolid(area);
            return;
        }
        // FillHollow tracks borders internally. Track the interior as well so
        // overlapping stamps never erase a visited tile within the same stroke.
        int width = doc.World.TilesWide;
        interior.RemoveAll(p => !doc.World.ValidTileLocation(p) ||
            editor._checkTiles[p.X + p.Y * width] == editor._checkTileGeneration);
        editor.FillHollow(area, interior);
        foreach (var p in interior)
            editor._checkTiles[p.X + p.Y * width] = editor._checkTileGeneration;
    }
}

public sealed class HammerTool() : AreaTool(EditorText.Get("tool_hammer_title"))
{
    protected override void ApplyTile(EditorSession doc, Vector2Int32 tile) =>
        doc.WorldEditor.TryAutoHammer(tile.X, tile.Y);
}

public sealed class MorphTool() : AreaTool(EditorText.Get("tool_morph_title"))
{
    private MorphBiomeDataApplier? _morpher;
    private HashSet<ushort>? _excluded;

    protected override void OnTile(EditorSession doc, Vector2Int32 tile, bool left, bool right, bool start)
    {
        if (start)
        {
            var options = doc.Tools.Morph;
            var settings = WorldConfiguration.GetMorphSettings(options.Mode);
            _morpher = settings.Biomes.TryGetValue(options.TargetBiome, out var target)
                ? MorphBiomeDataApplier.GetMorpher(target) : null;
            _excluded = options.ExcludedTiles.Select(t => (ushort)t.Id).ToHashSet();
        }
        if (_morpher != null) base.OnTile(doc, tile, left, right, start);
    }

    protected override void ApplyTile(EditorSession doc, Vector2Int32 tile)
    {
        ref var current = ref doc.World.Tiles[tile.X, tile.Y];
        if (_morpher == null ||
            ((!current.IsActive || _excluded!.Contains(current.Type)) && current.Wall == 0)) return;
        doc.UndoManager.SaveTile(tile);
        var level = MorphBiomeDataApplier.ComputeMorphLevel(doc.World, tile.Y);
        var neighbors = _morpher.ApplyMorph(doc.Tools.Morph, doc.World, ref current, level, tile,
            _excluded, doc.UndoManager, doc.Selection, doc.Sprites.AllSheets);
        doc.NotifyRegion(tile.X, tile.Y);
        if (neighbors != null)
            foreach (var p in neighbors) doc.NotifyRegion(p.X, p.Y);
    }
}
