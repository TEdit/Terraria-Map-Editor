using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Automation;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TEdit.Editor.Interaction;
using TEdit5.Editor;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Tools;

namespace TEdit5.Views.Tools;

// Both tool families use the same corner target, context menu and keyboard access.
public sealed class ToolRailButton : Button
{
    protected override Type StyleKeyOverride => typeof(Button);
    private ToolSelectionViewModel? _owner;
    private bool _drawing;
    private IDisposable? _hold;

    public ToolRailButton()
    {
        DataContextChanged += (_, _) =>
        {
            if (!this.IsAttachedToVisualTree()) return;
            Disconnect();
            Connect();
        };
    }
    private Enum Current => _drawing ? _owner!.Drawing.Kind : _owner!.Settings.Selection.Shape;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Connect();
    }

    private void Connect()
    {
        if (_owner != null) return;
        if (DataContext is not ToolSlot { HasFlyout: true } slot ||
            this.FindAncestorOfType<ToolSelectorView>()?.DataContext is not ToolSelectionViewModel tools) return;
        _owner = tools;
        _drawing = slot.Name == "Shape";
        tools.Settings.Selection.PropertyChanged += Changed;
        tools.Drawing.PropertyChanged += Changed;
        if (_drawing)
        {
            ContextFlyout = ShapePalette(tools);
            Refresh();
            return;
        }
        var menu = new MenuFlyout { Placement = PlacementMode.RightEdgeAlignedTop };
        foreach (Enum value in Enum.GetValues(Current.GetType()))
        {
            var item = new MenuItem
            {
                Tag = value, Header = ToolOptions.Label(value),
                Icon = new PathIcon { Data = Symbol(value), Width = 17, Height = 17 }
            };
            item.Click += (_, _) =>
            {
                if (!tools.SelectTool(slot.Name)) return;
                tools.Settings.Selection.Shape = (SelectionShape)value;
            };
            menu.Items.Add(item);
        }
        ContextFlyout = menu;
        Refresh();
    }

    private static Flyout ShapePalette(ToolSelectionViewModel tools)
    {
        var grid = new UniformGrid { Columns = 2 };
        var flyout = new Flyout
        {
            Placement = PlacementMode.RightEdgeAlignedTop,
            Content = new ScrollViewer { Content = grid, MaxHeight = 428 }
        };
        foreach (var kind in Enum.GetValues<Figure>())
        {
            var label = ToolOptions.Label(kind);
            var button = new ToggleButton
            {
                Tag = kind, Width = 34, Height = 31, Margin = new Thickness(1, .5),
                Padding = new Thickness(5), Background = Brushes.Transparent,
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                Content = new PathIcon { Data = Symbol(kind), Width = 18, Height = 18 }
            };
            ToolTip.SetTip(button, label);
            AutomationProperties.SetName(button, label);
            button.Click += (_, _) =>
            {
                if (tools.SelectTool("Shape")) tools.Drawing.Kind = kind;
                button.IsChecked = tools.Drawing.Kind == kind;
                flyout.Hide();
            };
            grid.Children.Add(button);
        }
        return flyout;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Disconnect();
        base.OnDetachedFromVisualTree(e);
    }

    private void Disconnect()
    {
        CancelHold();
        if (_owner != null)
        {
            _owner.Settings.Selection.PropertyChanged -= Changed;
            _owner.Drawing.PropertyChanged -= Changed;
            _owner = null;
            ContextFlyout?.Hide();
            ContextFlyout = null;
        }
    }

    private void Changed(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(SelectionOptions.Shape) or nameof(ShapeDraft.Kind)) Refresh();
    }

    private void Refresh()
    {
        if (Content is Grid grid && grid.Children[0] is PathIcon icon)
        {
            icon.Width = icon.Height = 17;
            icon.Margin = new Thickness(0, 0, 3, 3);
            icon.Data = Symbol(Current);
        }
        if (ContextFlyout is Flyout { Content: ScrollViewer { Content: UniformGrid gridItems } })
            foreach (ToggleButton button in gridItems.Children)
                button.IsChecked = Equals(button.Tag, Current);
        if (ContextFlyout is MenuFlyout menu)
            foreach (var entry in menu.Items)
                if (entry is MenuItem item) item.FontWeight = Equals(item.Tag, Current) ? FontWeight.Bold : FontWeight.Normal;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        var p = e.GetCurrentPoint(this);
        if (ContextFlyout != null && p.Properties.IsLeftButtonPressed &&
            p.Position.X >= Bounds.Width - 13 && p.Position.Y >= Bounds.Height - 13)
        {
            ContextFlyout.ShowAt(this);
            e.Handled = true;
            return;
        }
        base.OnPointerPressed(e);
        if (ContextFlyout == null || p.Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed) return;
        CancelHold();
        var pointer = e.Pointer;
        pointer.Capture(this);
        _hold = DispatcherTimer.RunOnce(() =>
        {
            _hold = null;
            if (!IsPressed || !IsEffectivelyEnabled || pointer.Captured != this || ContextFlyout == null) return;

            // End the button press so releasing over the icon cannot activate the old tool.
            pointer.Capture(null);
            ContextFlyout.ShowAt(this);
        }, TimeSpan.FromMilliseconds(400));
    }

    private void CancelHold()
    {
        _hold?.Dispose();
        _hold = null;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        CancelHold();
        base.OnPointerReleased(e);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        CancelHold();
        base.OnPointerCaptureLost(e);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (_hold != null && !new Rect(Bounds.Size).Contains(e.GetPosition(this))) CancelHold();
        base.OnPointerMoved(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (ContextFlyout != null && e.Key == Key.Down && e.KeyModifiers == KeyModifiers.Alt)
        {
            ContextFlyout.ShowAt(this);
            e.Handled = true;
            return;
        }
        base.OnKeyDown(e);
    }

    // Generate the palette from the same normalized silhouettes as the canvas.
    private static Geometry FigureIcon(Figure kind)
    {
        if (kind == Figure.QrCode)
            return Geometry.Parse("M0,0 H9 V9 H0 Z M2,2 V7 H7 V2 Z M11,0 H20 V9 H11 Z M13,2 V7 H18 V2 Z M0,11 H9 V20 H0 Z M2,13 V18 H7 V13 Z M11,11 H14 V14 H11 Z M16,11 H20 V17 H17 V14 H16 Z M11,16 H15 V20 H11 Z M17,18 H20 V20 H17 Z");
        var frame = new ShapeFrame(new Point(64, 64), 128, kind is Figure.Rectangle or Figure.Arrow ? 90 : 128, 0, 0);
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            foreach (var path in frame.Paths(kind, kind.Parameter().Default))
            {
                context.BeginFigure(new Point(path[0].X, path[0].Y), false);
                for (int i = 1; i < path.Length; i++)
                    if (path[i] != path[i - 1]) context.LineTo(new Point(path[i].X, path[i].Y));
                context.EndFigure(!kind.IsOpen());
            }
        }
        return geometry.GetWidenedGeometry(new Pen(Brushes.White, 10, lineJoin: PenLineJoin.Round));
    }

    private static Geometry Symbol(Enum kind) => kind switch
    {
        Figure figure => FigureIcon(figure),
        SelectionShape.Rectangle => EditorIcons.Get("SelectObject24"),
        SelectionShape.Wand => Geometry.Parse("M1,17 L12,6 15,9 4,20 Z M15,1 H17 V6 H15 Z M16,7 H21 V9 H16 Z M6,2 H8 V6 H6 Z M15,13 H17 V17 H15 Z"),
        SelectionShape.Brush => EditorIcons.Get("PaintBrush24"),
        SelectionShape.Move => Geometry.Parse("M10,0 L15,5 H11 V9 H15 V5 L20,10 15,15 V11 H11 V15 H15 L10,20 5,15 H9 V11 H5 V15 L0,10 5,5 V9 H9 V5 H5 Z"),
        SelectionShape.Lasso => Geometry.Parse("M6,14 C-4,10 1,0 10,0 C22,0 23,12 12,15 L11,13 C20,11 19,2 10,2 C2,2 0,9 7,12 Z M8,12 A3,3 0 1 1 7.99,12 M8,16 L16,19 15,21 7,18 Z"),
        SelectionShape.Ellipse => Geometry.Parse("M0,8 A10,8 0 1 1 20,8 A10,8 0 1 1 0,8 Z M2,8 A8,6 0 1 0 18,8 A8,6 0 1 0 2,8 Z"),
        SelectionShape.Polygon => Geometry.Parse("M10,0 L20,7 16,19 4,19 0,7 Z M10,2.5 L2.4,8 5.5,17 14.5,17 17.6,8 Z"),
        _ => Geometry.Parse("M0,0 H20 V16 H0 Z M2,2 V14 H18 V2 Z")
    };
}
