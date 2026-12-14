using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using System;
using System.ComponentModel;
using System.Threading;
using TEdit5.Controls.WorldRenderEngine.Layers;
using TEdit5.Controls.WorldRenderEngine;
using TEdit5.ViewModels;
using TEdit.Render;
using TEdit.Terraria;

namespace TEdit5.Controls;

public class SkiaMinimapRenderBox : Control
{
    private readonly GlyphRun _noSkia = NoSkiaCustomDrawOp.CreateMessage();
    private DocumentViewModel? _document;
    private PixelMap.Palette? _previewPalette;
    private int _refreshPending;

    static SkiaMinimapRenderBox()
    {
        FocusableProperty.OverrideDefaultValue(typeof(SkiaMinimapRenderBox), true);
        WorldProperty.Changed.AddClassHandler<SkiaMinimapRenderBox>((box, _) => box._previewPalette = null);
        AffectsRender<SkiaMinimapRenderBox>(
            ViewPortProperty,
            WorldProperty);
    }

    public SkiaMinimapRenderBox()
    {
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
        ClipToBounds = true;
        AttachedToVisualTree += (_, _) => Observe(DataContext as DocumentViewModel);
        DetachedFromVisualTree += (_, _) => Observe(null);
        DataContextChanged += (_, _) =>
        {
            if (VisualRoot != null) Observe(DataContext as DocumentViewModel);
        };
    }

    private void Observe(DocumentViewModel? document)
    {
        if (_document == document) return;
        if (_document != null)
        {
            _document.TilesChanged -= OnTilesChanged;
            _document.World.PropertyChanged -= OnWorldChanged;
            _document.Layers.PropertyChanged -= OnWorldChanged;
            WorldPalettes.Changed -= RequestRefresh;
        }
        _document = document;
        if (_document != null)
        {
            _document.TilesChanged += OnTilesChanged;
            _document.World.PropertyChanged += OnWorldChanged;
            _document.Layers.PropertyChanged += OnWorldChanged;
            WorldPalettes.Changed += RequestRefresh;
            InvalidateVisual();
        }
    }

    private void OnWorldChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is null or "" or nameof(World.GroundLevel) or nameof(World.RockLevel)
            or nameof(LayerSettings.MinimapBackground) or nameof(LayerSettings.ColorMode))
            RequestRefresh();
    }

    private void OnTilesChanged(int x, int y, int height, int width) => RequestRefresh();

    private void RequestRefresh()
    {
        // A bulk edit can notify once per tile, including from a worker thread.
        if (Interlocked.Exchange(ref _refreshPending, 1) != 0) return;
        Dispatcher.UIThread.Post(() =>
        {
            Interlocked.Exchange(ref _refreshPending, 0);
            if (_document != null) InvalidateVisual();
        }, DispatcherPriority.Render);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        var viewport = new Rect(Bounds.Size);
        context.Custom(new NoSkiaCustomDrawOp(viewport, _noSkia));
        context.Custom(new BackgroundGridCustomDrawOp(viewport, 4));
        if (World is { } world && viewport.Width > 0 && viewport.Height > 0)
        {
            var palette = _document == null
                ? _previewPalette ??= PixelMap.CreatePreviewPalette(world)
                : WorldPalettes.Get(_document.Layers.ColorMode);
            context.Custom(new MinimapPixelsCustomDrawOp(viewport, world, _document?.Layers.MinimapBackground ?? true, palette));
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (e.Pointer.Captured != this || _document is not { } doc ||
            Bounds.Width <= 0 || Bounds.Height <= 0) return;
        var p = e.GetPosition(this);
        doc.RequestFocus(Math.Clamp((int)(p.X / Bounds.Width * doc.World.TilesWide), 0, doc.World.TilesWide - 1),
            Math.Clamp((int)(p.Y / Bounds.Height * doc.World.TilesHigh), 0, doc.World.TilesHigh - 1));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.Pointer.Captured == this) e.Pointer.Capture(null);
    }

    /// <summary>
    /// Defines the <see cref="World"/> property.
    /// </summary>
    public static readonly StyledProperty<World?> WorldProperty =
        AvaloniaProperty.Register<SkiaMinimapRenderBox, World?>(nameof(World), null);

    /// <summary>
    /// Terraria World
    /// </summary>
    public World? World
    {
        get { return GetValue(WorldProperty); }
        set { SetValue(WorldProperty, value); }
    }

    /// <summary>
    /// Defines the <see cref="ViewPort"/> property.
    /// </summary>
    public static readonly StyledProperty<Rect> ViewPortProperty =
        AvaloniaProperty.Register<SkiaMinimapRenderBox, Rect>(nameof(ViewPort), new(0, 0, 0, 0));

    /// <summary>
    /// ViewPort Rectangle
    /// </summary>
    public Rect ViewPort
    {
        get { return GetValue(ViewPortProperty); }
        set { SetValue(ViewPortProperty, value); }
    }
}
