using System;
using TEdit.Editor;

namespace TEdit5.ViewModels.WorldPanels;

public sealed partial class ExpandWorldViewModel : ReactiveObject
{
    public int MinimumWidth { get; }
    public int MinimumHeight { get; }
    public int MaximumWidth => Math.Max(MinimumWidth, WorldTransform.MaxWidth);
    public int MaximumHeight => Math.Max(MinimumHeight, WorldTransform.MaxHeight);

    [Reactive] private int _newWidth;
    [Reactive] private int _newHeight;

    public ExpandWorldViewModel(int currentWidth, int currentHeight)
    {
        MinimumWidth = _newWidth = currentWidth;
        MinimumHeight = _newHeight = currentHeight;
    }
}
