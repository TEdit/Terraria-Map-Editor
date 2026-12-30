using System;
using System.Threading.Tasks;
using ReactiveUI;
using TEdit.Editor.Clipboard;
using TEdit.Editor.Session;
using TEdit.Editor.Undo;
using TEdit.Geometry;

namespace TEdit.Editor.Interaction;

/// <summary>Stages a clipboard operation independently of the source schematic and the world.</summary>
public class PasteState : ReactiveObject
{
    private readonly EditorSession _document;
    private ClipboardBuffer _buffer;
    private int _x, _y, _width, _height;

    public PasteState(EditorSession document, ClipboardBuffer buffer, PasteOptions options, Vector2Int32 cursor)
    {
        _document = document;
        Options = options;
        _buffer = buffer;
        _width = buffer.Size.X;
        _height = buffer.Size.Y;
        X = cursor.X;
        Y = cursor.Y;
    }

    public ClipboardBuffer Buffer => _buffer;
    public Selection Selection => _document.Selection;
    private bool _limitToSelection;
    public bool LimitToSelection
    {
        get => _limitToSelection;
        set => this.RaiseAndSetIfChanged(ref _limitToSelection, value);
    }
    public SelectionRegion? PreviewRegion() => Buffer.WritableRegion(_document.World, new(X, Y), Options,
        LimitToSelection ? _document.Selection.Region : null, Width, Height);
    public PasteOptions Options { get; }
    public int Width
    {
        get => _width;
        set => this.RaiseAndSetIfChanged(ref _width, Math.Clamp(value, 1, MaxWidth));
    }
    public int Height
    {
        get => _height;
        set => this.RaiseAndSetIfChanged(ref _height, Math.Clamp(value, 1, MaxHeight));
    }
    public int MaxWidth => Math.Max(Buffer.Size.X, _document.World.TilesWide);
    public int MaxHeight => Math.Max(Buffer.Size.Y, _document.World.TilesHigh);
    public int MaxX => _document.World.TilesWide - 1;
    public int MaxY => _document.World.TilesHigh - 1;
    public int X
    {
        get => _x;
        set => this.RaiseAndSetIfChanged(ref _x, Math.Clamp(value, 0, MaxX));
    }
    public int Y
    {
        get => _y;
        set => this.RaiseAndSetIfChanged(ref _y, Math.Clamp(value, 0, MaxY));
    }

    // Resize once from the original, even when typing several digits.
    private ClipboardBuffer SizedBuffer => Width == Buffer.Size.X && Height == Buffer.Size.Y
        ? Buffer : Buffer.Resize(Width, Height);

    public void FlipH() => Transform(SizedBuffer.FlipX());
    public void FlipV() => Transform(SizedBuffer.FlipY());
    public void RotateCW() => Transform(SizedBuffer.Rotate());
    public void RotateCCW() => Transform(SizedBuffer.Rotate().Rotate().Rotate());

    private void Transform(ClipboardBuffer transformed)
    {
        this.RaiseAndSetIfChanged(ref _buffer, transformed, nameof(Buffer));
        this.RaisePropertyChanged(nameof(MaxWidth));
        this.RaisePropertyChanged(nameof(MaxHeight));
        Width = transformed.Size.X;
        Height = transformed.Size.Y;
    }

    protected virtual bool IsCurrent => true;

    public async Task<bool> CommitAsync()
    {
        if (!IsCurrent || !(Options.PasteTiles || Options.PasteWalls || Options.PasteLiquids || Options.PasteSprites || Options.PasteWires))
            return false;

        var label = EditorText.Get("menu_edit_paste");
        using var operation = EditorOperation.TryStart(_document.Operations, label);
        if (operation == null) return false;

        int x = X, y = Y;
        int height = Math.Min(Height, _document.World.TilesHigh - y);
        int width = Math.Min(Width, _document.World.TilesWide - x);
        var buffer = SizedBuffer;
        var selection = _document.Selection;
        var before = SelectionHistoryState.Capture(selection);
        int index = _document.UndoManager.CurrentIndex;
        buffer.Paste(_document.World, new(x, y), _document.UndoManager, Options, label,
            LimitToSelection ? selection.Region : null);
        if (!LimitToSelection && before.IsActive && _document.UndoManager.CurrentIndex > index)
        {
            selection.IsActive = false;
            _document.UndoManager.History[index].PasteSelection = new(selection, before, SelectionHistoryState.Capture(selection));
        }
        // ClipboardBuffer starts the undo commit. Wait for the queued write before releasing the operation.
        await _document.UndoManager.SaveUndoAsync(label);
        _document.NotifyRegion(x, y, height, width);
        return true;
    }
}
