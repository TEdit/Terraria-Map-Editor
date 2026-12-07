using System;
using System.Globalization;
using ReactiveUI;
using TEdit.Geometry;

namespace TEdit.Editor.Undo;

public enum UndoHistoryState
{
    Applied,
    Current,
    Undone,
}

public sealed class UndoHistoryEntry : ReactiveObject
{
    internal UndoHistoryEntry(int position, string label, TimeSpan elapsed, SelectionHistoryChange? selection = null)
    {
        Position = position;
        Label = label;
        Elapsed = elapsed;
        Selection = selection;
    }

    private UndoHistoryState _state;

    public int Position { get; }
    public string Label { get; }
    public TimeSpan Elapsed { get; }
    internal SelectionHistoryChange? Selection { get; }
    public string ElapsedText => FormatElapsed(Elapsed, CultureInfo.CurrentCulture);

    internal static string FormatElapsed(TimeSpan elapsed, CultureInfo culture)
    {
        var milliseconds = Math.Round(elapsed.TotalMilliseconds);
        return milliseconds < 1000
            ? milliseconds.ToString("0", culture) + "ms"
            : elapsed.TotalSeconds.ToString("0.#", culture) + "s";
    }

    public UndoHistoryState State
    {
        get => _state;
        internal set => this.RaiseAndSetIfChanged(ref _state, value);
    }
}

internal readonly record struct SelectionHistoryState(RectangleInt32 Area, bool IsActive)
{
    internal static SelectionHistoryState Capture(Selection selection) => new(selection.SelectionArea, selection.IsActive);

    internal void Apply(Selection selection)
    {
        selection.SelectionArea = Area;
        selection.IsActive = IsActive;
    }
}

internal sealed record SelectionHistoryChange(Selection Target, SelectionHistoryState Before, SelectionHistoryState After);
