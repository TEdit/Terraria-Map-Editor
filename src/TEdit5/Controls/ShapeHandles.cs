using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using TEdit5.Editor;

namespace TEdit5.Controls;

// This layer does not capture input. The viewport owns drag, pan and zoom.
internal sealed class ShapeHandles : Control
{
    private static readonly Pen Edge = new(Brushes.White, 1.5);
    private static readonly Pen Shadow = new(Brushes.Black, 3);
    private static readonly Pen Frame = new(Brushes.White, 1, DashStyle.Dash);
    private static readonly Pen Border = new(Brushes.Black, 1.5);
    private ShapeDraft? _draft;
    private Point _origin;
    private double _zoom;

    public ShapeHandles()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
    }

    internal void Update(ShapeDraft? draft, Point origin, double zoom)
    {
        if (draft == null && _draft == null) return;
        _draft = draft;
        _origin = origin;
        _zoom = zoom;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (_draft is not { Active: true } draft) return;
        Point Screen(Point p) => new((p.X - _origin.X) * _zoom, (p.Y - _origin.Y) * _zoom);
        var frame = draft.Frame;
        Point[] corners = [frame.At(-1, -1), frame.At(1, -1), frame.At(1, 1), frame.At(-1, 1)];
        for (int i = 0; i < 4; i++)
            context.DrawLine(Frame, Screen(corners[i]), Screen(corners[(i + 1) % 4]));
        foreach (var path in draft.Paths)
        {
            var previous = draft.CanFill ? path[^1] : path[0];
            foreach (var p in path)
            {
                if (p == previous) continue;
                var a = Screen(new(previous.X + .5, previous.Y + .5));
                var b = Screen(new(p.X + .5, p.Y + .5));
                context.DrawLine(Shadow, a, b);
                context.DrawLine(Edge, a, b);
                previous = p;
            }
        }
        foreach (var handle in draft.Handles(_zoom))
        {
            var p = Screen(handle.Position);
            if (handle.Kind == Grip.Resize)
                context.DrawRectangle(Brushes.White, Border, new Rect(p.X - 4, p.Y - 4, 8, 8));
            else
            {
                bool rotate = handle.Kind == Grip.Rotate;
                var from = Screen(frame.At(0, rotate ? -1 : 1));
                context.DrawLine(Shadow, from, p);
                context.DrawLine(Edge, from, p);
                if (rotate) context.DrawEllipse(Brushes.LimeGreen, Border, p, 6, 6);
                else
                {
                    using var rotation = context.PushTransform(Matrix.CreateRotation(System.Math.PI / 4, p));
                    context.DrawRectangle(Brushes.Gold, Border, new Rect(p.X - 5, p.Y - 5, 10, 10));
                }
            }
        }
    }
}
