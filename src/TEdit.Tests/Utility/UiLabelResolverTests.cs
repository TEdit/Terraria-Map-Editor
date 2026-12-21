using System;
using System.Globalization;
using Shouldly;
using TEdit.Properties;
using TEdit.Terraria;

namespace TEdit.Tests.Utility;

[NotInParallel]
public class UiLabelResolverTests : IDisposable
{
    private readonly CultureInfo? _previousCulture = Language.Culture;

    public UiLabelResolverTests() => Language.Culture = CultureInfo.GetCultureInfo("en");
    public void Dispose() => Language.Culture = _previousCulture;

    // Original labels are identities in tiles.json; each has a whole-label translation resource.
    [Test]
    [Arguments("Off", "Off")]
    [Arguments("On", "On")]
    [Arguments("Monster Banner", "Monster Banner")]
    [Arguments("Left", "Left")]
    [Arguments("Right", "Right")]
    [Arguments("Small Decos", "Small Decos")]
    [Arguments("Forest Tree", "Forest Tree")]
    [Arguments("Topaz Tree", "Topaz Tree")]
    [Arguments("Amethyst Tree", "Amethyst Tree")]
    [Arguments("Sapphire Tree", "Sapphire Tree")]
    [Arguments("Emerald Tree", "Emerald Tree")]
    [Arguments("Ruby Tree", "Ruby Tree")]
    [Arguments("Diamond Tree", "Diamond Tree")]
    [Arguments("Amber Tree", "Amber Tree")]
    [Arguments("Vanity Tree Sakura", "Vanity Tree Sakura")]
    [Arguments("Vanity Tree Yellow Willow", "Vanity Tree Yellow Willow")]
    [Arguments("Ash Tree", "Ash Tree")]
    [Arguments("Single", "Single")]
    [Arguments("Small Rubble (1x1)", "Small Rubble (1x1)")]
    [Arguments("Flat", "Flat")]
    [Arguments("Endcap Right", "Endcap Right")]
    [Arguments("Endcap Left", "Endcap Left")]
    [Arguments("Attach Left", "Attach Left")]
    [Arguments("Attach Right", "Attach Right")]
    [Arguments("Attach Left Endcap", "Attach Left Endcap")]
    [Arguments("Attach Right Endcap", "Attach Right Endcap")]
    [Arguments("Stair Up-Right Riser", "Stair Up-Right Riser")]
    [Arguments("Stair Up-Right Stringer", "Stair Up-Right Stringer")]
    [Arguments("Stair Up-Left Riser", "Stair Up-Left Riser")]
    [Arguments("Stair Up-Left Stringer", "Stair Up-Left Stringer")]
    [Arguments("Stair Top Landing R", "Stair Top Landing Right")]
    [Arguments("Stair Top Landing L", "Stair Top Landing Left")]
    [Arguments("Stair Top Landing L-R", "Stair Top Landing Left–Right")]
    [Arguments("Stair Top Landing R Endcap", "Stair Top Landing Right Endcap")]
    [Arguments("Stair Top Landing L Endcap", "Stair Top Landing Left Endcap")]
    [Arguments("Stair Bottom Landing R", "Stair Bottom Landing Right")]
    [Arguments("Stair Bottom Landing L", "Stair Bottom Landing Left")]
    [Arguments("Stair Inset Up-Right 1", "Stair Inset Up-Right 1")]
    [Arguments("Stair Inset Up-Left 1", "Stair Inset Up-Left 1")]
    [Arguments("Stair Inset Up-Right 2", "Stair Inset Up-Right 2")]
    [Arguments("Stair Inset Up-Left 2", "Stair Inset Up-Left 2")]
    [Arguments("Stair Inset Up-Right 3", "Stair Inset Up-Right 3")]
    [Arguments("Stair Inset Up-Left 3", "Stair Inset Up-Left 3")]
    [Arguments("Stair Inverted Right", "Stair Inverted Right")]
    [Arguments("Stair Inverted Left", "Stair Inverted Left")]
    [Arguments("Medium Rubble (2x1)", "Medium Rubble (2x1)")]
    [Arguments("Decos (3x2) (Group 2)", "Decorations (3x2) (Group 2)")]
    [Arguments("Large Rubble (3x2) (Group 2)", "Large Rubble (3x2) (Group 2)")]
    [Arguments("Forest Short Plants", "Forest Short Plants")]
    [Arguments("Forest Tall Plants", "Forest Tall Plants")]
    [Arguments("Text Statue", "Text Statue")]
    [Arguments("Decos (3x2)", "Decorations (3x2)")]
    [Arguments("Large Rubble (3x2)", "Large Rubble (3x2)")]
    [Arguments("Pumpkin Plant", "Pumpkin Plant")]
    [Arguments("Boss Trophy", "Boss Trophy")]
    [Arguments("Critter Anchor", "Critter Anchor")]
    [Arguments("Forest Pot", "Forest Pot")]
    [Arguments("Corruption Short Plants", "Corruption Short Plants")]
    [Arguments("Jungle Short Plants", "Jungle Short Plants")]
    [Arguments("Hallow Short Plants", "Hallow Short Plants")]
    [Arguments("Crimson Short Plants", "Crimson Short Plants")]
    [Arguments("Ore Bars", "Ore Bars")]
    [Arguments("Jungle Plants Echo", "Jungle Plants Echo")]
    [Arguments("Locked", "Locked")]
    [Arguments("Jungle Large Plants", "Jungle Large Plants")]
    [Arguments("Crimstone Stalagmite 1x2", "Crimstone Stalagmite 1×2")]
    public void OriginalFrameLabels_ResolveToReadableEnglish(string original, string expected)
    {
        UiLabelResolver.Resolve(LocalizationUiLabels.FrameTextPrefix + original).ShouldBe(expected);
    }

    [Test]
    [Arguments("Anchor.Left")]
    [Arguments(LocalizationUiLabels.WallNaturalFormat)]
    [Arguments(LocalizationUiLabels.WallUnusedFormat)]
    [Arguments(LocalizationUiLabels.WallSky)]
    [Arguments(LocalizationUiLabels.WallUnbreakable)]
    [Arguments(LocalizationUiLabels.PaintNone)]
    public void FixedLabels_Resolve(string key)
    {
        UiLabelResolver.Resolve(key).ShouldNotBeNullOrWhiteSpace();
    }

    [Test]
    [Arguments("en", "Crimstone Stalagmite 1x2", "frame_text_crimstone_stalagmite_1x2")]
    [Arguments("de-DE", "Flat A", "frame_text_flat_a")]
    [Arguments("ar-BH", "Flat A", "frame_text_flat_a")]
    [Arguments("zh-Hans", "Blue Portal", "frame_text_blue_portal")]
    [Arguments("zh-Hans", "0 deg Left", "frame_text_0_deg_left")]
    public void GameFrameLabels_ResolveFromLanguageResources(string locale, string original, string key)
    {
        var culture = CultureInfo.GetCultureInfo(locale);
        Language.Culture = culture;

        var expected = Language.ResourceManager.GetString(key, culture);
        expected.ShouldNotBeNullOrWhiteSpace();

        var resolved = UiLabelResolver.Resolve(LocalizationUiLabels.FrameTextPrefix + original);
        resolved.ShouldBe(expected);

        if (!culture.TwoLetterISOLanguageName.Equals("en", StringComparison.OrdinalIgnoreCase))
        {
            var neutral = Language.ResourceManager.GetString(key, CultureInfo.InvariantCulture);
            resolved.ShouldNotBe(neutral);
            resolved.ShouldNotBe(original);
        }
    }

    [Test]
    [Arguments("Not A Real Frame Label")]
    [Arguments("Stair Top Landing Z")]
    [Arguments("Stair Inset Up-Right 99")]
    [Arguments("Endcap Left Endcap")]
    [Arguments("Stair Bottom Landing R Endcap")]
    public void UnknownFrameText_ReturnsNull(string original)
    {
        UiLabelResolver.Resolve(LocalizationUiLabels.FrameTextPrefix + original).ShouldBeNull();
    }

    [Test]
    public void MissingCultureTranslation_UsesReadableEnglishLabel()
    {
        Language.Culture = CultureInfo.GetCultureInfo("nl-NL");
        UiLabelResolver.Resolve(LocalizationUiLabels.FrameTextPrefix + "Stair Top Landing L-R")
            .ShouldBe("Stair Top Landing Left–Right");
    }

    [Test]
    [Arguments("de-DE")]
    [Arguments("zh-Hans")]
    [Arguments("ja-JP")]
    [Arguments("fr-FR")]
    [Arguments("es-ES")]
    [Arguments("ru-RU")]
    [Arguments("it-IT")]
    [Arguments("ko-KR")]
    [Arguments("pl-PL")]
    [Arguments("pt-BR")]
    [Arguments("zh-Hant")]
    [Arguments("ar-BH")]
    public void FullLabels_AreReadableInEveryUiCulture(string locale)
    {
        Language.Culture = CultureInfo.GetCultureInfo(locale);
        foreach (var original in new[]
        {
            "Endcap Left", "Attach Right", "Attach Left Endcap", "Flat A",
            "Stair Up-Right Riser", "Stair Up-Left Stringer",
            "Stair Top Landing L-R", "Stair Top Landing R Endcap",
            "Stair Bottom Landing L", "Stair Inset Up-Right 3", "Stair Inverted Left",
            "Small Rubble (1x1)", "Medium Rubble (2x1)",
            "Large Rubble (3x2) (Group 2)", "Decos (3x2) (Group 2)"
        })
        {
            var label = UiLabelResolver.Resolve(LocalizationUiLabels.FrameTextPrefix + original);
            label.ShouldNotBeNullOrWhiteSpace();
            label.ShouldNotContain("{0}");
            label.ShouldNotContain("{1}");
            label.ShouldNotContain("\n");
        }
    }
}
