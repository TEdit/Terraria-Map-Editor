using System.Threading.Tasks;
using TEdit.Editor.Clipboard;
using TEdit.Editor.Interaction;

namespace TEdit5.ViewModels.Tools;

public sealed class PasteViewModel(DocumentViewModel document, ClipboardBuffer buffer)
    : PasteState(document.Session, buffer, document.PasteOptions,
        new((int)document.CursorTileCoordinate.X, (int)document.CursorTileCoordinate.Y))
{
    internal ClipboardMapping? Materials { get; } = buffer.Materials?.Resolve(document.World.TwldData);

    protected override bool IsCurrent => document.Paste == this;

    public void Cancel()
    {
        if (document.Paste == this && document.Operation == null) document.Paste = null;
    }

    public Task AcceptAsync() => ApplyAsync(repeat: false);
    public Task StampAsync() => ApplyAsync(document.InstantPaste);

    private async Task ApplyAsync(bool repeat)
    {
        if (await CommitAsync() && !repeat && IsCurrent)
            document.Paste = null;
    }
}
