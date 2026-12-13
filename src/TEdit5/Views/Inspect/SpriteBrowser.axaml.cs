using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using System;
using TEdit.Properties;
using TEdit.Terraria.Objects;
using TEdit5.Services;
using TEdit5.ViewModels.Inspect;

namespace TEdit5.Views.Inspect;

public partial class SpriteBrowser : UserControl
{
    // The viewport owner can supply a template for a TEdit.Terraria.Objects.SpriteItem.
    public IDataTemplate? ThumbnailTemplate { get; }
    private static readonly IDataTemplate DefaultThumbnail =
        new FuncDataTemplate<SpriteItem>((_, _) => new TilePreview { Kind = "Sprite" }, supportsRecycling: true);

    public static readonly DirectProperty<SpriteBrowser, bool> HasThumbnailsProperty =
        AvaloniaProperty.RegisterDirect<SpriteBrowser, bool>(nameof(HasThumbnails), b => b.HasThumbnails);

    private bool _hasThumbnails;
    public bool HasThumbnails => _hasThumbnails;

    private void UpdateAvailability()
    {
        bool available = ThumbnailTemplate == DefaultThumbnail
            ? SpritePreviews.IsAvailable || DataContext is SpriteBrowserViewModel { HasModSprites: true }
            : ThumbnailTemplate != null;
        if (_hasThumbnails == available) return;
        SetAndRaise(HasThumbnailsProperty, ref _hasThumbnails, available);
        (SheetList?.ItemsPanelRoot as SpriteWrapPanel)?.ResetLayout();
        (StyleList?.ItemsPanelRoot as SpriteWrapPanel)?.ResetLayout();
    }

    public SpriteBrowser() : this(DefaultThumbnail) { }

    public SpriteBrowser(IDataTemplate? thumbnailTemplate)
    {
        ThumbnailTemplate = thumbnailTemplate;
        InitializeComponent();
        SheetList.ItemTemplate = StyleList.ItemTemplate = new FuncDataTemplate<object>((item, _) => Cell(item));
        SizeSlider.ValueChanged += (_, _) => (SheetList.ItemsPanelRoot as SpriteWrapPanel)?.ResetLayout();
        UpdateAvailability();
        DataContextChanged += (_, _) => UpdateAvailability();
        AttachedToVisualTree += (_, _) =>
        {
            AppTextures.Changed += UpdateAvailability;
            UpdateAvailability();
        };
        DetachedFromVisualTree += (_, _) => AppTextures.Changed -= UpdateAvailability;
    }

    internal static string Describe(object? item) => item switch
    {
        SpriteSheet sheet => sheet.LocalizedName + Environment.NewLine +
            string.Format(Language.sprite_tile_id_format, sheet.Tile) + Environment.NewLine +
            string.Format(Language.sprite_styles_format, sheet.Styles.Count),
        SpriteItem style => style.LocalizedName + Environment.NewLine +
            string.Format(Language.sprite_style_format, style.Style),
        _ => string.Empty
    };

    private Control? Cell(object? item)
    {
        if (item == null) return null;
        var sprite = item is SpriteSheet sheet ? sheet.Default : (SpriteItem)item;
        var description = Describe(item);
        var root = new Grid { Background = Brushes.Transparent };
        var fallback = new TextBlock
        {
            Text = description.Replace(Environment.NewLine, " · "), VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        root.Children.Add(fallback);
        var tip = new StackPanel { MaxWidth = 200, Spacing = 4 };
        if (ThumbnailTemplate?.Build(sprite) is { } preview)
        {
            preview.DataContext = sprite;
            root.Children.Add(preview);
            if (preview is Image image)
            {
                // Reuse this cell's async result. A tooltip never opens a second texture or owns the bitmap.
                var enlarged = new Image { MaxWidth = 128, MaxHeight = 128, Stretch = Stretch.Uniform };
                RenderOptions.SetBitmapInterpolationMode(enlarged, BitmapInterpolationMode.None);
                tip.Children.Add(enlarged);
                void UpdateImage()
                {
                    enlarged.Source = image.Source;
                    fallback.IsVisible = image.Source == null;
                    enlarged.IsVisible = !fallback.IsVisible;
                }
                image.PropertyChanged += (_, args) => { if (args.Property == Image.SourceProperty) UpdateImage(); };
                UpdateImage();
            }
            else fallback.IsVisible = false;
        }
        foreach (var line in description.Split(Environment.NewLine))
            tip.Children.Add(new TextBlock
            {
                Text = line, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
                FontWeight = tip.Children.Count <= 1 ? FontWeight.Bold : FontWeight.Normal
            });
        ToolTip.SetTip(root, tip);
        ToolTip.SetShowDelay(root, 100);
        return root;
    }

    private void ClearSelection(object? sender, RoutedEventArgs e) =>
        (DataContext as SpriteBrowserViewModel)?.Clear();

    // Preserve the user's splitter position as the style pane grows, clamping only
    // the available space when the sidebar shrinks or the search row wraps.
    private void FitPanes(object? sender, SizeChangedEventArgs args)
    {
        var rows = ((Grid)sender!).RowDefinitions;
        rows[0].MaxHeight = Math.Max(rows[0].MinHeight, args.NewSize.Height - rows[1].ActualHeight - rows[2].MinHeight);
    }

    private void FitToolbar(object? sender, SizeChangedEventArgs args)
    {
        bool narrow = args.NewSize.Width < VanillaToggle.DesiredSize.Width + ModsToggle.DesiredSize.Width +
            ClearButton.DesiredSize.Width + 150;
        Grid.SetColumnSpan(SearchGroup, narrow ? 4 : 1);
        Grid.SetRow(VanillaToggle, narrow ? 1 : 0);
        Grid.SetRow(ModsToggle, narrow ? 1 : 0);
        Grid.SetRow(ClearButton, narrow ? 1 : 0);
        ((Grid)sender!).RowSpacing = narrow ? 4 : 0;
    }

    private async void EditSprite(object? sender, RoutedEventArgs e)
    {
        if (DataContext is SpriteBrowserViewModel { SelectedTile: { } tile } model &&
            TopLevel.GetTopLevel(this) is Window owner)
            await new SpriteSheetEditorWindow(tile, model.Edit(tile, model.SelectedStyle?.Style ?? 0)).ShowDialog(owner);
    }
}
