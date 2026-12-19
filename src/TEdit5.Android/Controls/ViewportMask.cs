using TEdit.Editor.Search;
using TEdit.Terraria;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Inspect;

namespace TEdit5.Android.Controls;

/// <summary>
/// Active Filter / Search highlight mask for Android Skia viewport (matching WorldPixelChunks.ViewportMask).
/// </summary>
internal readonly record struct ViewportMask(FilterOptions? Filter, SearchResults? Find, float Darken, float Desaturate)
{
    public static ViewportMask From(DocumentViewModel doc)
    {
        var filter = doc.Inspection.IsFilterEnabled ? doc.Inspection.Filter : null;
        var find = doc.Inspection.Results.HasOverlay ? doc.Inspection.Results : null;
        return new(find == null ? filter : null, find,
            (float)(filter?.Darken ?? doc.Layers.FilterDarkenAmount / 100.0),
            (float)(filter?.Desaturate ?? .75));
    }

    public bool IsDarken => Find != null || Filter is { Hide: false };

    public bool IsMasked(World world, int x, int y) => Find != null
        ? !Find.IsHighlighted(x, y)
        : Filter != null && !Filter.Query.Matches(world, x, y);
}
