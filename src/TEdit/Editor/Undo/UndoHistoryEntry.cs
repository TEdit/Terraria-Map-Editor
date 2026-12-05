using ReactiveUI;

namespace TEdit.Editor.Undo;

public enum UndoHistoryState
{
    Applied,
    Current,
    Undone,
}

public sealed class UndoHistoryEntry : ReactiveObject
{
    internal UndoHistoryEntry(int position, string label)
    {
        Position = position;
        Label = label;
    }

    private UndoHistoryState _state;

    public int Position { get; }
    public string Label { get; }

    public UndoHistoryState State
    {
        get => _state;
        internal set => this.RaiseAndSetIfChanged(ref _state, value);
    }
}
