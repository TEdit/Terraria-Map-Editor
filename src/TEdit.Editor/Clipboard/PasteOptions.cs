namespace TEdit.Editor.Clipboard;

using ReactiveUI;
using ReactiveUI.SourceGenerators;

public partial class PasteOptions : ReactiveObject
{
    [Reactive] private bool _pasteEmpty = true;
    [Reactive] private bool _pasteTiles = true;
    [Reactive] private bool _pasteWalls = true;
    [Reactive] private bool _pasteLiquids = true;
    [Reactive] private bool _pasteWires = true;
    [Reactive] private bool _pasteSprites = true;
    [Reactive] private bool _pasteOverTiles = true;

    public bool HasAction => PasteTiles || PasteWalls || PasteLiquids || PasteWires || PasteSprites || PasteEmpty;
}
