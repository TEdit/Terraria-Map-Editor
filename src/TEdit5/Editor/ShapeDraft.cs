using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using TEdit.Editor;
using TEdit.Geometry;
using TEdit.Properties;
using TEdit5.ViewModels;

namespace TEdit5.Editor;

public sealed class ShapeTool() : DocumentTool("Shape", Language.tool_brush_shape_label)
{
    internal double Zoom { get; set; } = 1;

    protected override void OnPress(DocumentViewModel doc, Point point, bool right)
    {
        if (right) doc.ToolSelection.Drawing.Cancel();
        else doc.ToolSelection.Drawing.Begin(point, Zoom);
    }

    protected override void OnDrag(DocumentViewModel doc, Point point, Avalonia.Input.KeyModifiers modifiers) =>
        doc.ToolSelection.Drawing.Drag(point, modifiers.HasFlag(Avalonia.Input.KeyModifiers.Shift));

    protected override void OnRelease(DocumentViewModel doc, Vector2Int32 tile) => doc.ToolSelection.Drawing.End();
}

// Coordinates are in world tiles. Keep the untransformed dimensions and the transform
// separate so repeated toolbar edits never resample an already rounded polygon.
internal readonly partial record struct ShapeFrame(Point Center, int Width, int Height, double Rotation, double Skew)
{
    private double Angle => Rotation * Math.PI / 180;
    private double Shear => Math.Tan(Skew * Math.PI / 180);

    public Vector Transform(double x, double y)
    {
        var (sin, cos) = Math.SinCos(Angle);
        x += y * Shear;
        return new(x * cos - y * sin, x * sin + y * cos);
    }

    public Vector Local(Vector delta)
    {
        var (sin, cos) = Math.SinCos(Angle);
        double y = delta.Y * cos - delta.X * sin;
        return new(delta.X * cos + delta.Y * sin - y * Shear, y);
    }

    public Point At(double x, double y) => Center + Transform(x * Width / 2, y * Height / 2);
}

internal enum Grip { Create, Move, Resize, Rotate, Skew }
internal readonly record struct ShapeHandle(Grip Kind, Point Position, int X = 0, int Y = 0);

public sealed class ShapeDraft : ReactiveObject
{
    public const int MaxSize = 32768;
    private Figure _kind;
    private bool _filled, _active, _dragged;
    private readonly Dictionary<Figure, int> _parameters = new();
    private string _qrText = "";
    private bool[][] _modules = [];
    private ShapeFrame _frame = new(default, 16, 12, 0, 0);
    private ShapeFrame _initial;
    private Point _anchor;
    private ShapeHandle? _drag;
    private SelectionRegion? _footprint, _background;
    private bool _useSecondary;
    private Vector2Int32[][]? _paths;
    internal Vector2Int32[][] Paths => _paths ??= _frame.Paths(Kind, Parameter);
    internal ShapeFrame Frame => _frame;
    public bool Active { get => _active; private set => this.RaiseAndSetIfChanged(ref _active, value); }
    public bool IsQr => Kind == Figure.QrCode;
    public bool CanFill => !Kind.IsOpen() && !IsQr;
    public bool TwoTone => UseSecondary && CanUseSecondary;
    public bool ShowFilled => CanFill && !TwoTone;
    public bool CanUseSecondary => IsQr || CanFill;
    public bool UsesBrush => !IsQr && (TwoTone || !CanFill || !Filled);
    public bool UseSecondary
    {
        get => _useSecondary;
        set
        {
            this.RaiseAndSetIfChanged(ref _useSecondary, value);
            SecondaryChanged();
        }
    }

    private void SecondaryChanged()
    {
        InvalidateTip();
        this.RaisePropertyChanged(nameof(TwoTone));
        this.RaisePropertyChanged(nameof(ShowFilled));
        this.RaisePropertyChanged(nameof(UsesBrush));
    }

    public Figure Kind
    {
        get => _kind;
        set
        {
            if (value == _kind) return;
            End();
            InvalidateGeometry();
            this.RaiseAndSetIfChanged(ref _kind, value);
            if (IsQr) SetFrame(_frame with { Rotation = 0, Skew = 0 });
            this.RaisePropertyChanged(nameof(CanFill));
            this.RaisePropertyChanged(nameof(TwoTone));
            this.RaisePropertyChanged(nameof(CanUseSecondary));
            this.RaisePropertyChanged(nameof(ShowFilled));
            this.RaisePropertyChanged(nameof(UsesBrush));
            this.RaisePropertyChanged(nameof(IsQr));
            this.RaisePropertyChanged(nameof(Ready));
            this.RaisePropertyChanged(nameof(HasParameter));
            this.RaisePropertyChanged(nameof(ParameterLabel));
            this.RaisePropertyChanged(nameof(ParameterMin));
            this.RaisePropertyChanged(nameof(ParameterMax));
            this.RaisePropertyChanged(nameof(Parameter));
        }
    }

    public int ParameterMin => Kind.Parameter().Min;
    public int ParameterMax => Kind.Parameter().Max;
    public bool HasParameter => Kind.Parameter().Key.Length != 0;
    public string? ParameterLabel => HasParameter ? Language.ResourceManager.GetString(Kind.Parameter().Key, Language.Culture) : null;
    public int Parameter
    {
        get => _parameters.GetValueOrDefault(Kind, Kind.Parameter().Default);
        set
        {
            var spec = Kind.Parameter();
            if (!HasParameter) return;
            _parameters[Kind] = Math.Clamp(value, spec.Min, spec.Max);
            InvalidateGeometry();
            this.RaisePropertyChanged();
        }
    }

    public bool Ready => !IsQr || _modules.Length > 0 && Math.Min(Width, Height) >= _modules.Length;
    public string QrHint => _modules.Length == 0 ? Language.shape_qr_text
        : string.Format(Language.shape_qr_size, _modules.Length);
    public string QrText
    {
        get => _qrText;
        set
        {
            value ??= string.Empty;
            if (_qrText == value) return;
            _modules = [];
            if (value.Length is > 0 and <= 256)
            {
                using var data = QRCoder.QRCodeGenerator.GenerateQrCode(value, QRCoder.QRCodeGenerator.ECCLevel.M);
                _modules = data.ModuleMatrix.Select(row => row.Cast<bool>().ToArray()).ToArray();
            }
            InvalidateTip();
            this.RaiseAndSetIfChanged(ref _qrText, value);
            this.RaisePropertyChanged(nameof(QrHint));
            this.RaisePropertyChanged(nameof(Ready));
        }
    }

    // Center whole modules, including the quiet zone. Never stretch the two axes independently.
    private SelectionRegion QrRegion(RectangleInt32 clip, bool full = false)
    {
        if (!Ready) return SelectionRegion.Empty;
        int scale = Math.Min(Width, Height) / _modules.Length;
        int size = scale * _modules.Length;
        int x = (int)Math.Floor(_frame.Center.X - size / 2d);
        int y = (int)Math.Floor(_frame.Center.Y - size / 2d);
        var area = RectangleInt32.Intersect(new(x, y, size, size), clip);
        if (area.Width <= 0 || area.Height <= 0) return SelectionRegion.Empty;
        if (full) return SelectionRegion.Rectangle(area);
        return SelectionRegion.FromPredicate(area, (i, j) => _modules[(j - y) / scale][(i - x) / scale]);
    }

    public bool Filled
    {
        get => _filled;
        set
        {
            _footprint = null;
            this.RaiseAndSetIfChanged(ref _filled, value);
            this.RaisePropertyChanged(nameof(UsesBrush));
        }
    }
    public int Width { get => _frame.Width; set => SetFrame(_frame with { Width = Math.Clamp(value, 1, MaxSize) }); }
    public int Height { get => _frame.Height; set => SetFrame(_frame with { Height = Math.Clamp(value, 1, MaxSize) }); }
    public double Rotation { get => _frame.Rotation; set => SetFrame(_frame with { Rotation = Math.Clamp(value, -180, 180) }); }
    public double Skew { get => _frame.Skew; set => SetFrame(_frame with { Skew = Math.Clamp(value, -75, 75) }); }

    private void SetFrame(ShapeFrame value)
    {
        if (IsQr) value = value with { Rotation = 0, Skew = 0 };
        var old = _frame;
        if (old == value) return;
        _frame = value;
        InvalidateGeometry();
        if (old.Width != Width) this.RaisePropertyChanged(nameof(Width));
        if (old.Height != Height) this.RaisePropertyChanged(nameof(Height));
        if (old.Rotation != Rotation) this.RaisePropertyChanged(nameof(Rotation));
        if (old.Skew != Skew) this.RaisePropertyChanged(nameof(Skew));
        if (IsQr) this.RaisePropertyChanged(nameof(Ready));
        this.RaisePropertyChanged(nameof(Frame));
    }

    internal IEnumerable<ShapeHandle> Handles(double zoom)
    {
        if (!IsQr)
        {
            var normal = _frame with { Skew = 0 };
            yield return new(Grip.Rotate, _frame.At(0, -1) + normal.Transform(0, -24 / zoom));
            yield return new(Grip.Skew, _frame.At(0, 1) + normal.Transform(0, 24 / zoom));
        }
        for (int y = -1; y <= 1; y++)
        for (int x = -1; x <= 1; x++)
        {
            if (x == 0 && (y == 0 || Width * zoom < 30) || y == 0 && Height * zoom < 30) continue;
            yield return new(Grip.Resize, _frame.At(x, y), x, y);
        }
    }

    internal ShapeHandle Hit(Point p, double zoom)
    {
        if (!Active) return new(Grip.Create, p);
        var delta = _frame.Local(p - _frame.Center);
        if (((Vector)(p - _frame.Center)).Length * zoom <= 4) return new(Grip.Move, p);
        var nearest = Handles(zoom).MinBy(h => ((Vector)(h.Position - p)).Length);
        if (((Vector)(nearest.Position - p)).Length * zoom <= 7) return nearest;
        return new(Math.Abs(delta.X) <= Width / 2d && Math.Abs(delta.Y) <= Height / 2d ? Grip.Move : Grip.Create, p);
    }

    internal void Begin(Point p, double zoom)
    {
        _anchor = p;
        _dragged = false;
        _initial = _frame;
        _drag = Hit(p, zoom);
        if (_drag.Value.Kind != Grip.Create) return;
        if (Active)
        {
            // An outside click must not discard or relocate an existing draft.
            End();
            return;
        }
        // A click places the current numeric size. A drag defines a new box.
        SetFrame(_frame with { Center = new Point(Math.Floor(p.X) + Width / 2d, Math.Floor(p.Y) + Height / 2d) });
        Active = true;
    }

    internal void Drag(Point p, bool snap)
    {
        if (_drag is not { } handle) return;
        var start = _initial;
        var delta = p - _anchor;
        var local = start.Local(delta);
        switch (handle.Kind)
        {
            case Grip.Create:
                double x = Math.Floor(_anchor.X), y = Math.Floor(_anchor.Y);
                double dx = Math.Floor(p.X) - x, dy = Math.Floor(p.Y) - y;
                if (dx == 0 && dy == 0 && !_dragged) return;
                _dragged = true;
                if (snap)
                {
                    double side = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    dx = Math.CopySign(side, dx);
                    dy = Math.CopySign(side, dy);
                }
                dx = Math.Clamp(dx, 1 - MaxSize, MaxSize - 1);
                dy = Math.Clamp(dy, 1 - MaxSize, MaxSize - 1);
                SetFrame(new(new(x + .5 + dx / 2, y + .5 + dy / 2), (int)Math.Abs(dx) + 1, (int)Math.Abs(dy) + 1,
                    start.Rotation, start.Skew));
                break;
            case Grip.Move:
                SetFrame(start with { Center = start.Center + new Vector(Math.Round(delta.X), Math.Round(delta.Y)) });
                break;
            case Grip.Rotate:
                var a = _anchor - start.Center;
                var b = p - start.Center;
                double angle = start.Rotation + (Math.Atan2(b.Y, b.X) - Math.Atan2(a.Y, a.X)) * 180 / Math.PI;
                Rotation = Math.IEEERemainder(snap ? Math.Round(angle / 15) * 15 : Math.Round(angle, 1), 360);
                break;
            case Grip.Skew:
                var unskewed = start with { Skew = 0 };
                double shear = Math.Tan(start.Skew * Math.PI / 180) + 2 * unskewed.Local(delta).X / start.Height;
                Skew = Math.Round(Math.Atan(shear) * 180 / Math.PI, 1);
                break;
            case Grip.Resize:
                int w = Math.Clamp(start.Width + (int)Math.Round(local.X) * handle.X, 1, MaxSize);
                int h = Math.Clamp(start.Height + (int)Math.Round(local.Y) * handle.Y, 1, MaxSize);
                if (snap && handle.X * handle.Y != 0)
                {
                    double scale = Math.Max(w / (double)start.Width, h / (double)start.Height);
                    w = Math.Clamp((int)Math.Round(start.Width * scale), 1, MaxSize);
                    h = Math.Clamp((int)Math.Round(start.Height * scale), 1, MaxSize);
                }
                SetFrame(start with { Width = w, Height = h, Center = start.Center +
                    start.Transform((w - start.Width) * handle.X / 2d, (h - start.Height) * handle.Y / 2d) });
                break;
        }
    }

    internal void End() => _drag = null;
    internal void InvalidateTip() => _background = _footprint = null;
    private void InvalidateGeometry()
    {
        _paths = null;
        InvalidateTip();
    }
    public void Cancel()
    {
        End();
        InvalidateTip();
        Active = false;
    }

    internal SelectionRegion Footprint(DocumentViewModel doc)
    {
        if (!Active) return SelectionRegion.Empty;
        if (_footprint != null) return _footprint;
        var clip = new RectangleInt32(0, 0, doc.World.TilesWide, doc.World.TilesHigh);
        if (IsQr) return _footprint = QrRegion(clip);
        if (!UsesBrush) return _footprint = Interior(clip);
        var region = SelectionRegion.Empty;
        foreach (var path in Paths)
        {
            var stroke = SelectionRegion.BrushOutline(path, doc.ToolSelection.Brush, clip, closed: CanFill);
            region = region.Combine(stroke, SelectionCombine.Add);
        }
        return _footprint = region;
    }

    private SelectionRegion Interior(RectangleInt32 clip)
    {
        var region = SelectionRegion.Polygon(Paths[0], clip);
        for (int i = 1; i < Paths.Length; i++)
            region = region.Combine(SelectionRegion.Polygon(Paths[i], clip), SelectionCombine.Subtract);
        return region;
    }

    internal SelectionRegion Background(DocumentViewModel doc)
    {
        if (!Active || !TwoTone || !Ready) return SelectionRegion.Empty;
        if (_background != null) return _background;
        var clip = new RectangleInt32(0, 0, doc.World.TilesWide, doc.World.TilesHigh);
        var full = IsQr ? QrRegion(clip, full: true) : Interior(clip);
        return _background = full.Combine(Footprint(doc), SelectionCombine.Subtract);
    }

    internal void Apply(DocumentViewModel doc)
    {
        if (!Active || doc.Operation != null || doc.Paste != null || !doc.ToolSelection.CanApplyShape ||
            doc.ToolSelection.Document != doc) return;
        using var operation = doc.Session.EnterMutation();
        var region = Footprint(doc);
        var background = Background(doc);
        var secondary = background.Count == 0 ? null : doc.ToolSelection.Library.Secondary!.CreatePicker();
        int before = doc.UndoManager.CurrentIndex;
        var editor = doc.WorldEditor;
        editor.BeginOperation();
        var batch = new List<Vector2Int32>(4096);
        bool Paint(SelectionRegion area, TilePicker picker)
        {
            bool painted = false;
            foreach (var (x, y, width) in area.Runs(area.Bounds))
            for (int i = 0; i < width; i++)
            {
                batch.Add(new(x + i, y));
                if (batch.Count < 4096) continue;
                painted |= editor.FillSolid(batch, picker);
                batch.Clear();
            }
            if (batch.Count != 0) painted |= editor.FillSolid(batch, picker);
            batch.Clear();
            return painted;
        }
        bool primaryUsed, secondaryUsed;
        bool suppressed = editor.SuppressNotify;
        try
        {
            editor.SuppressNotify = true;
            primaryUsed = Paint(region, editor.TilePicker);
            secondaryUsed = secondary != null && Paint(background, secondary);
        }
        finally
        {
            editor.SuppressNotify = suppressed;
            // Keep a partial write undoable even if a later batch fails.
            doc.UndoManager.SaveUndo(Language.tool_brush_shape_label);
            Cancel();
            Rotation = Skew = 0;
            var bounds = region.Count == 0 ? background.Bounds : background.Count == 0 ? region.Bounds
                : RectangleInt32.Union(region.Bounds, background.Bounds);
            if (!suppressed && (region.Count != 0 || background.Count != 0))
                doc.Session.NotifyRegion(bounds.X, bounds.Y, bounds.Height, bounds.Width);
        }
        if (doc.UndoManager.CurrentIndex > before)
        {
            var library = doc.ToolSelection.Library;
            var current = library.Current();
            if (secondaryUsed) library.RecordEdit(current with { Brush = library.Secondary });
            if (primaryUsed) library.RecordEdit(current);
        }
    }
}
