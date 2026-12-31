using System;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using TEdit.Geometry;

namespace TEdit.Editor;

public partial class Selection : ReactiveObject, ISelection
{
    private RectangleInt32 _area;
    private SelectionRegion? _shape;

    // Rectangles stay allocation-free on the existing ISelection path. An assignment
    // from a rectangle-only client must also replace a same-bounds irregular shape.
    public RectangleInt32 SelectionArea
    {
        get => _area;
        set => Restore(value, null, IsActive);
    }

    [Reactive] private bool _isActive;
    internal SelectionRegion? Shape => _shape;
    public SelectionRegion Region => !IsActive ? SelectionRegion.Empty : _shape ?? SelectionRegion.Rectangle(_area);
    public int Count => !IsActive ? 0 : _shape?.Count ?? _area.Width * _area.Height;

    internal void Restore(RectangleInt32 area, SelectionRegion? shape, bool active)
    {
        if (_area == area && _shape == shape && IsActive == active) return;
        if (!_area.Equals(area) || _shape != shape)
        {
            this.RaisePropertyChanging(nameof(SelectionArea));
            _area = area;
            _shape = shape;
            this.RaisePropertyChanged(nameof(SelectionArea));
        }
        IsActive = active;
        this.RaisePropertyChanged(nameof(Count));
    }

    public void SetRegion(SelectionRegion region) =>
        Restore(region.Bounds, region.IsRectangle || region.Count == 0 ? null : region, region.Count > 0);

    public bool IsValid(Vector2Int32 p) => IsValid(p.X, p.Y);
    public bool IsValid(int x, int y) => !IsActive || (_shape?.Contains(x, y) ?? _area.Contains(x, y));

    public void SetRectangle(Vector2Int32 p1, Vector2Int32 p2) =>
        Restore(new(Math.Min(p1.X, p2.X), Math.Min(p1.Y, p2.Y),
            Math.Abs(p2.X - p1.X) + 1, Math.Abs(p2.Y - p1.Y) + 1), null, true);
}
