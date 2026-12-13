using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using TEdit.Terraria.Objects;
using TEdit5.Services;
using TEdit5.ViewModels.Inspect;

namespace TEdit5.Views.Inspect;

/// <summary>Wrap sprite cells using frame metadata, without decoding offscreen thumbnails.</summary>
public sealed class SpriteWrapPanel : VirtualizingPanel
{
    // Matches the two pixels of padding and border and one pixel of margin on each side.
    private const int Inset = 10;
    private readonly Dictionary<int, Control> _visible = [];
    private Rect _viewport;
    private Rect[] _cells = [];
    private double _width, _height;
    private int _pending = -1;

    public SpriteWrapPanel()
    {
        EffectiveViewportChanged += (_, args) =>
        {
            if (_viewport == args.EffectiveViewport) return;
            _viewport = args.EffectiveViewport;
            InvalidateMeasure();
        };
    }

    internal void ResetLayout()
    {
        if (ItemsControl is ListBox { SelectedIndex: var selected } &&
            (uint)selected < _cells.Length && _cells[selected].Intersects(_viewport))
            _pending = selected;
        _cells = [];
        _height = 0;
        InvalidateMeasure();
    }

    protected override void OnItemsChanged(IReadOnlyList<object?> items, NotifyCollectionChangedEventArgs e)
    {
        // The browser replaces the arrays on every search, version change or sheet edit.
        foreach (int index in _visible.Keys.ToArray()) Release(index);
        ResetLayout();
        if (ItemsControl is ListBox { Scroll: { } scroll }) scroll.Offset = default;
        _pending = -1;
    }

    private void LayoutCells(double width)
    {
        var browser = this.FindAncestorOfType<SpriteBrowser>();
        var vm = browser?.DataContext as SpriteBrowserViewModel;
        _width = width;
        _cells = new Rect[Items.Count];
        double edge = Math.Min(width, Math.Clamp(vm?.ThumbnailSize ?? 48, 16, 128) + Inset);
        int columns = Math.Max(1, (int)(width / edge));
        double gap = (width - columns * edge) / (columns + 1);
        double x = 0, y = 0, rowHeight = 0;
        for (int i = 0; i < Items.Count; i++)
        {
            if (browser?.HasThumbnails != true)
                _cells[i] = new Rect(0, i * 30, width, 30);
            else if (Items[i] is SpriteSheet)
                _cells[i] = new Rect(gap + i % columns * (edge + gap), i / columns * edge, edge, edge);
            else if (Items[i] is SpriteItem sprite)
            {
                // The lower pane uses natural sprite dimensions, independent of the sheet slider.
                var size = StyleSize(sprite, vm);
                var w = Math.Min(width, size.Width + Inset);
                var h = size.Height + Inset;
                if (x > 0 && x + w > width)
                {
                    y += rowHeight;
                    rowHeight = x = 0;
                }
                _cells[i] = new Rect(x, y, w, h);
                rowHeight = Math.Max(rowHeight, h);
                x += w;
            }
        }
        _height = _cells.Length == 0 ? 0 : Math.Max(y + rowHeight, _cells[^1].Bottom);
    }

    private static Size StyleSize(SpriteItem sprite, SpriteBrowserViewModel? vm)
    {
        if (vm?.Tile(sprite.Tile) is not { } tile) return new Size(16, 16);
        if (SpritePreviews.SpecialSource(sprite, tile, -1, vm.World) is { } source)
            return new Size(source.Rect.Width, source.Rect.Height);
        if (SpritePreviews.Dropper(sprite.Tile) != null) return new Size(16, 16);
        var (crop, grid) = SpritePreviews.Cells(sprite, tile, -1, vm.RowHeights(sprite.Tile));
        return new Size(Math.Max(1, crop.Width - (grid.Columns - 1) * grid.GapX),
                        Math.Max(1, crop.Height - (grid.Rows - 1) * grid.GapY));
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = double.IsFinite(availableSize.Width) ? Math.Max(1, availableSize.Width) : 320;
        if (_width != width || _cells.Length != Items.Count)
        {
            if (ItemsControl is ListBox { SelectedIndex: var selected } &&
                (uint)selected < _cells.Length && _cells[selected].Intersects(_viewport))
                _pending = selected;
            LayoutCells(width);
        }
        // One row of overscan avoids visible blanks during wheel scrolling.
        var view = _viewport.Height > 0 ? _viewport.Inflate(new Thickness(0, 80)) : new Rect(0, 0, width, 80);
        foreach (int index in _visible.Keys.ToArray())
            if (!_cells[index].Intersects(view) && index != _pending && !_visible[index].IsKeyboardFocusWithin)
                Release(index);
        for (int i = 0; i < _cells.Length; i++)
            if (_cells[i].Intersects(view) || i == _pending)
                Realize(i).Measure(_cells[i].Size);
        return new Size(width, _height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var (index, control) in _visible) control.Arrange(_cells[index]);
        if ((uint)_pending < _cells.Length)
        {
            int index = _pending;
            _pending = -1;
            this.BringIntoView(_cells[index]);
        }
        return finalSize;
    }

    private Control Realize(int index)
    {
        if (_visible.TryGetValue(index, out var existing)) return existing;
        var generator = ItemContainerGenerator!;
        var item = Items[index];
        generator.NeedsContainer(item, index, out var key);
        var container = generator.CreateContainer(item, index, key);
        _visible[index] = container;
        generator.PrepareItemContainer(container, item, index);
        AutomationProperties.SetName(container, SpriteBrowser.Describe(item));
        AddInternalChild(container);
        generator.ItemContainerPrepared(container, item, index);
        return container;
    }

    private void Release(int index)
    {
        var row = _visible[index];
        _visible.Remove(index);
        RemoveInternalChild(row);
        ItemContainerGenerator!.ClearItemContainer(row);
    }

    protected override Control? ContainerFromIndex(int index) => _visible.GetValueOrDefault(index);
    protected override int IndexFromContainer(Control container) =>
        _visible.FirstOrDefault(pair => pair.Value == container, new(-1, container)).Key;
    protected override IEnumerable<Control> GetRealizedContainers() => _visible.Values;

    protected override Control? ScrollIntoView(int index)
    {
        if ((uint)index >= Items.Count) return null;
        _pending = index;
        InvalidateMeasure();
        return Realize(index);
    }

    protected override IInputElement? GetControl(NavigationDirection direction, IInputElement? from, bool wrap)
    {
        if (_cells.Length == 0) return null;
        var index = from is Control current ? IndexFromContainer(current) : -1;
        if (direction == NavigationDirection.Last) return ScrollIntoView(_cells.Length - 1);
        if (direction == NavigationDirection.First || index < 0) return ScrollIntoView(0);
        if (direction is NavigationDirection.Up or NavigationDirection.Down)
        {
            var origin = _cells[index];
            var step = direction == NavigationDirection.Up ? -1 : 1;
            int i = index + step;
            while ((uint)i < _cells.Length && _cells[i].Y == origin.Y) i += step;
            if ((uint)i >= _cells.Length) return null;
            int closest = i;
            for (; (uint)i < _cells.Length && _cells[i].Y == _cells[closest].Y; i += step)
                if (Math.Abs(_cells[i].Center.X - origin.Center.X) < Math.Abs(_cells[closest].Center.X - origin.Center.X))
                    closest = i;
            return ScrollIntoView(closest);
        }
        int target = direction switch
        {
            NavigationDirection.Left or NavigationDirection.Previous => index - 1,
            NavigationDirection.Right or NavigationDirection.Next => index + 1,
            _ => -1
        };
        return ScrollIntoView(target);
    }
}
