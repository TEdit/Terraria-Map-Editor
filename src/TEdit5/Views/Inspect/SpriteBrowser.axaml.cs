using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Interactivity;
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

    private void UpdateAvailability() => SetAndRaise(HasThumbnailsProperty, ref _hasThumbnails,
        ThumbnailTemplate == DefaultThumbnail
            ? SpritePreviews.IsAvailable || DataContext is SpriteBrowserViewModel { HasModSprites: true }
            : ThumbnailTemplate != null);

    public SpriteBrowser() : this(DefaultThumbnail) { }

    public SpriteBrowser(IDataTemplate? thumbnailTemplate)
    {
        ThumbnailTemplate = thumbnailTemplate;
        UpdateAvailability();
        InitializeComponent();
        DataContextChanged += (_, _) => UpdateAvailability();
        AttachedToVisualTree += (_, _) =>
        {
            AppTextures.Changed += UpdateAvailability;
            UpdateAvailability();
        };
        DetachedFromVisualTree += (_, _) => AppTextures.Changed -= UpdateAvailability;
    }

    private void ClearSelection(object? sender, RoutedEventArgs e) =>
        (DataContext as SpriteBrowserViewModel)?.Clear();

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
