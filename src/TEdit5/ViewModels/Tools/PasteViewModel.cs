using System;
using System.Threading.Tasks;
using TEdit.Editor.Clipboard;
using TEdit.Properties;

namespace TEdit5.ViewModels.Tools;

/// <summary>Stages a clipboard operation independently of the source schematic and the world.</summary>
public sealed class PasteViewModel : ReactiveObject
{
    private readonly DocumentViewModel _document;
    private ClipboardBuffer _buffer;
    private int _x, _y, _width, _height;

    public PasteViewModel(DocumentViewModel document, ClipboardBuffer buffer)
    {
        _document = document;
        _buffer = buffer;
        _width = buffer.Size.X;
        _height = buffer.Size.Y;
        X = (int)document.CursorTileCoordinate.X;
        Y = (int)document.CursorTileCoordinate.Y;
    }

    public ClipboardBuffer Buffer => _buffer;
    public PasteOptions Options => _document.PasteOptions;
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

    public void Cancel()
    {
        if (_document.Paste == this && _document.Operation == null) _document.Paste = null;
    }

    public Task AcceptAsync() => CommitAsync(repeat: false);

    public Task StampAsync() => CommitAsync(repeat: _document.InstantPaste);

    private async Task CommitAsync(bool repeat)
    {
        if (_document.Paste != this ||
            !(Options.PasteTiles || Options.PasteWalls || Options.PasteLiquids || Options.PasteSprites || Options.PasteWires))
            return;

        using var operation = _document.TryBeginOperation(Language.menu_edit_paste);
        if (operation == null) return;

        int x = X, y = Y;
        int height = Math.Min(Height, _document.World.TilesHigh - y);
        int width = Math.Min(Width, _document.World.TilesWide - x);
        var buffer = SizedBuffer;
        _document.Selection.IsActive = false;
        buffer.Paste(_document.World, new(x, y), _document.UndoManager, Options, Language.menu_edit_paste);
        // ClipboardBuffer starts the undo commit. Wait for the queued write before releasing the operation.
        await _document.UndoManager.SaveUndoAsync(Language.menu_edit_paste);
        _document.NotifyRegion(x, y, height, width);
        if (!repeat && _document.Paste == this) _document.Paste = null;
    }
}
