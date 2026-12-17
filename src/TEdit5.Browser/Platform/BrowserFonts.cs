using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Media;
using Avalonia.Media.Fonts;
using Avalonia.Platform;
using TEdit5.Services;
using TEdit5.Views;

namespace TEdit5.Platform;

internal sealed class BrowserFonts
{
    private const int FontFetchTimeoutMs = 60_000;
    private const string MenuCjkFamily = "TEdit Menu CJK";

    private byte[]? _languageFont;
    private readonly string? _languageFamily;

    internal bool Failed { get; private set; }

    private BrowserFonts(byte[]? languageFont, string? languageFamily, bool failed)
    {
        _languageFont = languageFont;
        _languageFamily = languageFamily;
        Failed = failed;
    }

    internal static CultureInfo ResolveLanguage(EditorPreferences preferences)
    {
        var candidate = string.IsNullOrWhiteSpace(preferences.Language)
            ? CultureInfo.CurrentUICulture.Name
            : preferences.Language.Trim();

        CultureInfo culture;
        try
        {
            culture = string.IsNullOrWhiteSpace(candidate)
                ? CultureInfo.GetCultureInfo("en")
                : CultureInfo.GetCultureInfo(candidate);
        }
        catch (CultureNotFoundException error)
        {
            DesktopDiagnostics.Warn("preferences.language.failed", error);
            culture = CultureInfo.GetCultureInfo("en");
        }

        if (!MainWindow.CanDisplay(culture.Name))
            culture = CultureInfo.GetCultureInfo("en");

        return TranslatedCulture(culture);
    }

    /// <summary>
    /// Browsers often report only "ja" or "ko". The translations are named "ja-JP" and "ko-KR", which a lookup
    /// from the shorter name never reaches, so the page would fetch a large font and still show English.
    /// </summary>
    private static CultureInfo TranslatedCulture(CultureInfo culture)
    {
        var parts = culture.Name.Split('-');
        return parts[0] switch
        {
            "zh" => CultureInfo.GetCultureInfo(IsTraditionalChinese(parts) ? "zh-Hant" : "zh-Hans"),
            "ja" => CultureInfo.GetCultureInfo("ja-JP"),
            "ko" => CultureInfo.GetCultureInfo("ko-KR"),
            _ => culture
        };
    }

    /// <summary>Shows English for this session. Dates and times change too, because they can contain CJK text.</summary>
    internal static void UseEnglish()
    {
        var english = CultureInfo.GetCultureInfo("en");
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = english;
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = english;
    }

    internal static (string FileName, string FamilyName)? FontSpecForCulture(string? cultureName)
    {
        if (string.IsNullOrWhiteSpace(cultureName)) return null;
        var parts = cultureName.Trim().Split('-', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return null;

        return parts[0].ToLowerInvariant() switch
        {
            "zh" => IsTraditionalChinese(parts)
                ? ("NotoSansCJKtc-Regular.otf", "Noto Sans CJK TC")
                : ("NotoSansCJKsc-Regular.otf", "Noto Sans CJK SC"),
            "ja" => ("NotoSansCJKjp-Regular.otf", "Noto Sans CJK JP"),
            "ko" => ("NotoSansCJKkr-Regular.otf", "Noto Sans CJK KR"),
            _ => null
        };
    }

    private static bool IsTraditionalChinese(string[] parts)
    {
        for (int i = 1; i < parts.Length; i++)
        {
            if (parts[i].Equals("Hans", StringComparison.OrdinalIgnoreCase)) return false;
            if (parts[i].Equals("Hant", StringComparison.OrdinalIgnoreCase)) return true;
        }
        for (int i = 1; i < parts.Length; i++)
        {
            if (parts[i].Equals("TW", StringComparison.OrdinalIgnoreCase) ||
                parts[i].Equals("HK", StringComparison.OrdinalIgnoreCase) ||
                parts[i].Equals("MO", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    internal static async Task<BrowserFonts> LoadAsync(string? cultureName)
    {
        if (FontSpecForCulture(cultureName) is not { } spec)
            return new BrowserFonts(null, null, failed: false);

        var url = $"fonts/{spec.FileName}";
        try
        {
            await Page.FetchFileAsync(url, FontFetchTimeoutMs);
            var bytes = Page.TakeFile(url);
            if (bytes is not { Length: > 0 })
            {
                Console.Error.WriteLine($"Web font '{url}' was empty.");
                return new BrowserFonts(null, null, failed: true);
            }
            return new BrowserFonts(bytes, spec.FamilyName, failed: false);
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"Failed to load web font '{url}': {error.Message}");
            return new BrowserFonts(null, null, failed: true);
        }
    }

    internal IReadOnlyList<FontFallback> BuildFallbacks()
    {
        var list = new List<FontFallback>(2);
        if (_languageFamily is not null)
            list.Add(new FontFallback { FontFamily = new FontFamily($"fonts:WebFallback#{_languageFamily}") });

        list.Add(new FontFallback { FontFamily = new FontFamily($"fonts:WebFallback#{MenuCjkFamily}") });
        return list;
    }

    internal void Register(FontManager fontManager)
    {
        var collection = new WebFontCollection();
        if (_languageFont is { Length: > 0 } bytes)
        {
            try
            {
                using var stream = new MemoryStream(bytes, writable: false);
                if (!collection.Add(stream, _languageFamily ?? "language-font"))
                    Failed = true;
            }
            catch (Exception error)
            {
                // A damaged font must not stop the editor from starting.
                Console.Error.WriteLine($"Failed to load web font '{_languageFamily}': {error.Message}");
                Failed = true;
            }
            finally
            {
                // Release the ~16 MB buffer once Skia/Avalonia has loaded the typeface.
                _languageFont = null;
            }
        }

        // Always load the tiny menu-label subset so native CJK names never render as boxes.
        try
        {
            using var stream = AssetLoader.Open(new Uri("avares://TEdit5/Assets/Fonts/menu-cjk.otf"));
            collection.Add(stream, "menu-cjk.otf");
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"Failed to load embedded font 'menu-cjk.otf': {error.Message}");
        }

        fontManager.AddFontCollection(collection);
    }

    private sealed class WebFontCollection : FontCollectionBase
    {
        public override Uri Key { get; } = new("fonts:WebFallback", UriKind.Absolute);

        internal bool Add(Stream stream, string label)
        {
            if (TryAddGlyphTypeface(stream, out _)) return true;
            Console.Error.WriteLine($"Failed to register glyph typeface for '{label}'.");
            return false;
        }
    }
}
