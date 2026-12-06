using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using TEdit.Properties;
using TEdit.Terraria.Loaders;

namespace TEdit;

/// <summary>
/// Supplies <see cref="TEdit.Terraria.LocalizationUiLabels"/> from Language.resx: fixed labels
/// (frame anchors, wall markers) and game-data labels from the bundled locale JSON.
/// </summary>
internal static class UiLabelResolver
{
    private static readonly ConcurrentDictionary<string, Dictionary<string, string>> FrameLabelsByLocale = new();

    public static string? Resolve(string key)
    {
        if (key.StartsWith(TEdit.Terraria.LocalizationUiLabels.FrameTextPrefix, StringComparison.Ordinal))
            return ResolveFrameLabel(key[TEdit.Terraria.LocalizationUiLabels.FrameTextPrefix.Length..]);

        return ResolveFixedUiLabel(key);
    }

    /// <summary>Maps a bestiary category ("Lunar Event") to bestiary_category_lunar_event.</summary>
    public static string? ResolveBestiaryCategory(string category) => ResolveSlug("bestiary_category_", category);

    private static string? ResolveFrameLabel(string english)
    {
        var key = BuildSlug("frame_text_", english);
        var culture = Language.Culture ?? CultureInfo.CurrentUICulture;
        if (Language.ResourceManager.GetString(key, culture) is { } resource)
            return resource;

        // Arabic has editor frame labels but no bundled Terraria language pack.
        var locale = culture.TwoLetterISOLanguageName == "ar" ? "ar-BH" : LocalizationLoader.GetLocale(culture);
        var labels = FrameLabelsByLocale.GetOrAdd(locale, static name => LocalizationLoader.LoadLocalization(name).FrameLabels);
        if (labels.TryGetValue(key, out var label))
            return label;
        if (locale == "en-US")
            return null;

        var fallback = FrameLabelsByLocale.GetOrAdd("en-US", static name => LocalizationLoader.LoadLocalization(name).FrameLabels);
        return fallback.GetValueOrDefault(key);
    }

    /// <summary>Looks up "{prefix}{slug}"; the slug lowercases and collapses non-alphanumerics into one underscore.</summary>
    private static string? ResolveSlug(string prefix, string english) =>
        Language.ResourceManager.GetString(BuildSlug(prefix, english), Language.Culture);

    private static string BuildSlug(string prefix, string english)
    {
        var slug = new System.Text.StringBuilder(prefix, english.Length + prefix.Length);
        bool lastUnderscore = true;
        foreach (char ch in english.ToLowerInvariant())
        {
            if (ch is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                slug.Append(ch);
                lastUnderscore = false;
            }
            else if (!lastUnderscore)
            {
                slug.Append('_');
                lastUnderscore = true;
            }
        }
        if (lastUnderscore && slug[^1] == '_')
            slug.Length--;

        return slug.ToString();
    }

    private static string? ResolveFixedUiLabel(string key) => key switch
    {
        "Anchor.None" => TEdit.Properties.Language.frame_anchor_none,
        "Anchor.Left" => TEdit.Properties.Language.frame_anchor_left,
        "Anchor.Right" => TEdit.Properties.Language.frame_anchor_right,
        "Anchor.Top" => TEdit.Properties.Language.frame_anchor_top,
        "Anchor.Bottom" => TEdit.Properties.Language.frame_anchor_bottom,
        "Anchor.Center" => TEdit.Properties.Language.frame_anchor_center,
        TEdit.Terraria.LocalizationUiLabels.WallNaturalFormat => TEdit.Properties.Language.wall_natural_format,
        TEdit.Terraria.LocalizationUiLabels.WallUnusedFormat => TEdit.Properties.Language.wall_unused_format,
        TEdit.Terraria.LocalizationUiLabels.WallSky => TEdit.Properties.Language.wall_sky,
        TEdit.Terraria.LocalizationUiLabels.WallUnbreakable => TEdit.Properties.Language.wall_unbreakable,
        TEdit.Terraria.LocalizationUiLabels.PaintNone => TEdit.Properties.Language.common_none,
        _ => null
    };
}
