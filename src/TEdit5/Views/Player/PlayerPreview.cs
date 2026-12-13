using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using TEdit.Terraria.Player;
using TEdit5.Services;
using TEdit5.ViewModels.Player;

namespace TEdit5.Views.Player;

/// <summary>One owned image per live portrait or appearance option.</summary>
public sealed class PlayerPreview : Image
{
    private static readonly SemaphoreSlim Workers = new(2);
    private PlayerEditorViewModel? _editor;
    private CancellationTokenSource? _pending;

    public PlayerPreview()
    {
        IsHitTestVisible = false;
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        AppTextures.Changed += Refresh;
        BindEditor();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        AppTextures.Changed -= Refresh;
        Clear();
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (this.IsAttachedToVisualTree()) BindEditor();
    }

    private void BindEditor()
    {
        Clear();
        _editor = DataContext as PlayerEditorViewModel;
        if (_editor != null) _editor.PortraitChanged += Refresh;
        Refresh();
    }

    private void Clear()
    {
        if (_editor != null) _editor.PortraitChanged -= Refresh;
        _editor = null;
        _pending?.Cancel();
        _pending = null;
        Replace(null);
    }

    private void Replace(Bitmap? bitmap)
    {
        var previous = Source as Bitmap;
        Source = bitmap;
        previous?.Dispose();
    }

    private async void Refresh()
    {
        _pending?.Cancel();
        var editor = _editor;
        var option = DataContext as AppearanceChoice;
        if (!AppTextures.IsAvailable || (editor == null && option == null))
        {
            Replace(null);
            return;
        }

        using var request = _pending = new CancellationTokenSource();
        try
        {
            // Coalesce slider changes while keeping the last complete portrait visible.
            if (editor != null && Source != null) await Task.Delay(50, request.Token);
            await Workers.WaitAsync(request.Token);
            try
            {
                request.Token.ThrowIfCancellationRequested();
                var outfit = editor == null ? default : PlayerOutfit.Resolve(editor);
                var bitmap = await Task.Run(() => option != null
                    ? RenderOption(option)
                    : PlayerPortrait.RenderPreview(editor!.Player, 4, outfit.Head, outfit.Body, outfit.Legs,
                        outfit.HeadDye, outfit.BodyDye, outfit.LegsDye, outfit.ShowHair), request.Token);
                if (request.IsCancellationRequested) bitmap?.Dispose();
                else Replace(bitmap);
            }
            finally { Workers.Release(); }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex) { Trace.TraceWarning(ex.ToString()); }
        finally
        {
            if (_pending == request) _pending = null;
        }
    }

    private static Bitmap? RenderOption(AppearanceChoice option)
    {
        if (option.IsHair) return PlayerPortrait.RenderHair(option.Index);
        var mannequin = new PlayerCharacter();
        mannequin.Appearance.SkinVariant = (byte)option.Index;
        return PlayerPortrait.RenderPreview(mannequin, 2);
    }
}
