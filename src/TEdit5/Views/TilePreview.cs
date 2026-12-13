using System;
using System.ComponentModel;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Inspect;
using TEdit5.Views.Inspect;
using TEdit.Terraria;
using TEdit.Terraria.Objects;

namespace TEdit5.Views;

/// <summary>Small material and item images shared by buttons and recycled picker rows.</summary>
public sealed class TilePreview : Image
{
    public static readonly StyledProperty<string> KindProperty =
        AvaloniaProperty.Register<TilePreview, string>(nameof(Kind), "Tile");
    public static readonly StyledProperty<int> IdProperty =
        AvaloniaProperty.Register<TilePreview, int>(nameof(Id), -1);
    public static readonly StyledProperty<int> VariantProperty =
        AvaloniaProperty.Register<TilePreview, int>(nameof(Variant), -1);
    public static readonly StyledProperty<int> UProperty =
        AvaloniaProperty.Register<TilePreview, int>(nameof(U), -1);
    public static readonly StyledProperty<int> VProperty =
        AvaloniaProperty.Register<TilePreview, int>(nameof(V), -1);

    public string Kind { get => GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public int Id { get => GetValue(IdProperty); set => SetValue(IdProperty, value); }
    public int Variant { get => GetValue(VariantProperty); set => SetValue(VariantProperty, value); }
    public int U { get => GetValue(UProperty); set => SetValue(UProperty, value); }
    public int V { get => GetValue(VProperty); set => SetValue(VProperty, value); }

    private CancellationTokenSource? _pending;
    private ModPreviewKey? _itemKey;
    private bool _settingItem;
    private SpriteBrowserViewModel? _browser;

    public TilePreview()
    {
        Stretch = Stretch.Uniform;
        IsHitTestVisible = false;
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
    }

    // Mod items can share NetId 0. Update both parts before a recycled slot refreshes.
    public void SetItem(Item item)
    {
        var key = ModPreviewKey.ForItem(item);
        // A mod slot can retain a vanilla placeholder ID even if its archive is missing.
        var id = item.IsModItem ? 0 : item.NetId;
        if (Kind == "Item" && Id == id && _itemKey == key) return;
        _settingItem = true;
        try
        {
            Kind = "Item";
            Id = id;
            _itemKey = key;
        }
        finally { _settingItem = false; }
        if (this.IsAttachedToVisualTree()) Refresh();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (_settingItem) return;
        if (change.Property == KindProperty || change.Property == IdProperty) _itemKey = null;
        if ((change.Property == KindProperty || change.Property == IdProperty || change.Property == VariantProperty ||
             change.Property == UProperty || change.Property == VProperty) && this.IsAttachedToVisualTree())
            Refresh();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (Kind == "Sprite" && this.IsAttachedToVisualTree())
        {
            TrackBrowser(this.FindAncestorOfType<SpriteBrowser>()?.DataContext as SpriteBrowserViewModel);
            Refresh();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (Kind == "Sprite") TrackBrowser(this.FindAncestorOfType<SpriteBrowser>()?.DataContext as SpriteBrowserViewModel);
        AppTextures.Changed += Refresh;
        Refresh();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        TrackBrowser(null);
        AppTextures.Changed -= Refresh;
        ClearPreview();
        base.OnDetachedFromVisualTree(e);
    }

    private void TrackBrowser(SpriteBrowserViewModel? browser)
    {
        if (_browser == browser) return;
        if (_browser != null) _browser.PropertyChanged -= PreviewVariantChanged;
        _browser = browser;
        if (_browser != null) _browser.PropertyChanged += PreviewVariantChanged;
    }

    private void PreviewVariantChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(SpriteBrowserViewModel.SelectedBiomeIndex)
            && DataContext is SpriteItem sprite && _browser?.Tile(sprite.Tile)?.BiomeVariants?.Count > 0)
            Refresh();
    }

    private void ClearPreview()
    {
        _pending?.Cancel();
        _pending = null;
        var previous = Source as Bitmap;
        Source = null;
        previous?.Dispose();
    }

    internal ModPreviewKey? ResolveModKey()
    {
        if (Kind == "Item") return _itemKey;
        if (Kind == "Sprite" && DataContext is SpriteItem sprite && sprite.Tile >= WorldConfiguration.TileCount)
        {
            var tile = _browser?.ModTile(sprite.Tile);
            if (tile != null) return ModPreviewKey.ForTile(tile, style: sprite, heights: _browser?.RowHeights(sprite.Tile));
            return ModPreviewKey.ForMaterial("Tile", sprite.Tile, sprite.UV.X, sprite.UV.Y,
                (TopLevel.GetTopLevel(this)?.DataContext as MainWindowViewModel)?.SelectedDocument?.World.TwldData);
        }

        if (!(Kind == "Tile" && Id >= WorldConfiguration.TileCount ||
              Kind == "Wall" && Id >= WorldConfiguration.WallCount)) return null;
        var shell = TopLevel.GetTopLevel(this)?.DataContext as MainWindowViewModel;
        var world = shell?.SelectedDocument?.World.TwldData;
        if (shell != null && world == null) return null;
        return ModPreviewKey.ForMaterial(Kind, Id, U, V, world);
    }

    private async void Refresh()
    {
        ClearPreview();
        var sprite = Kind == "Sprite" ? DataContext as SpriteItem : null;
        if (!this.IsAttachedToVisualTree()) return;
        var modKey = ResolveModKey();
        if (modKey == null && ((Id < 0 && sprite == null) || Kind == "Wall" && Id >= WorldConfiguration.WallCount ||
            !SpritePreviews.IsAvailable)) return;
        using var request = new CancellationTokenSource();
        _pending = request;
        try
        {
            Bitmap? bitmap;
            if (modKey is { } mod)
            {
                bitmap = await SpritePreviews.LoadModAsync(mod.ModName, mod.Category, mod.Name, request.Token, mod.Crop);
                if (bitmap == null && mod.AllowOriginFallback)
                    bitmap = await SpritePreviews.LoadModAsync(mod.ModName, mod.Category, mod.Name, request.Token,
                        new PixelRect(0, 0, 16, 16));
            }
            else
                bitmap = sprite == null
                    ? await SpritePreviews.PreviewAsync(Kind, Id, U, V, request.Token, Variant)
                    : await SpritePreviews.ThumbnailAsync(sprite, request.Token, _browser?.Tile(sprite.Tile),
                        _browser?.SelectedSheet?.Tile == sprite.Tile ? _browser.SelectedBiomeIndex : -1,
                        _browser?.World, _browser?.RowHeights(sprite.Tile));
            if (_pending == request) Source = bitmap;
            else bitmap?.Dispose();
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        finally
        {
            if (_pending == request) _pending = null;
        }
    }
}
