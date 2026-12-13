using System.Globalization;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit.UI;
using Shouldly;

namespace TEdit.Tests.Utility;

[NotInParallel]
public class StatusBarLocalizationTests
{
    [Test]
    [Arguments("de-DE", "[leer]")]
    [Arguments("zh-Hans", "[空]")]
    [Arguments("ja-JP", "[空]")]
    public void EmptyTileAndPaint_UseSelectedLanguage(string locale, string emptyLabel)
    {
        var previous = Language.Culture;
        try
        {
            Language.Culture = CultureInfo.GetCultureInfo(locale);
            var status = new MouseTile { Tile = new Tile() };
            status.TileName.ShouldBe(emptyLabel);
            status.Paint.ShouldBe(Language.common_none);
        }
        finally { Language.Culture = previous; }
    }

    [Test]
    [Arguments("de-DE")]
    [Arguments("zh-Hans")]
    [Arguments("ja-JP")]
    public void ExtrasAndPaintLabels_UseSelectedLanguage(string locale)
    {
        var previous = Language.Culture;
        try
        {
            Language.Culture = CultureInfo.GetCultureInfo(locale);
            var status = new MouseTile
            {
                Tile = new Tile
                {
                    InActive = true, Actuator = true, WireRed = true, WireBlue = true,
                    TileColor = 1, WallColor = 2
                }
            };
            status.TileExtras.ShouldContain(Language.mask_section_inactive, Case.Sensitive);
            status.TileExtras.ShouldContain(Language.mask_section_actuator, Case.Sensitive);
            status.TileExtras.ShouldContain(Language.tool_paint_wire_red, Case.Sensitive);
            status.TileExtras.ShouldContain(Language.tool_paint_wire_blue, Case.Sensitive);
            status.Paint.ShouldStartWith(Language.statusbar_tile_label + ":", Case.Sensitive);
            status.Paint.ShouldContain(Language.statusbar_wall_label + ":", Case.Sensitive);
        }
        finally { Language.Culture = previous; }
    }

    [Test]
    [Arguments("de-DE")]
    [Arguments("zh-Hans")]
    [Arguments("ja-JP")]
    public void ReportedMissingLabels_HaveTranslationsWithoutParentFallback(string locale)
    {
        var resources = Language.ResourceManager.GetResourceSet(
            CultureInfo.GetCultureInfo(locale), true, false)!;
        foreach (var key in new[]
        {
            "wall_sky", "common_air", "statusbar_empty_tile", "about_version",
            "dialog_legacy_world_prompt", "dialog_legacy_world_title",
            "dialog_legacy_tmodloader_prompt", "dialog_legacy_tmodloader_title"
        })
        {
            var text = resources.GetString(key);
            string.IsNullOrWhiteSpace(text).ShouldBeFalse($"Missing {locale}: {key}");
            if (key.EndsWith("_prompt", StringComparison.Ordinal))
            {
                text.ShouldContain("{0}", Case.Sensitive);
                string.Format(text!, 123).ShouldContain("123", Case.Sensitive);
            }
        }
    }

    [Test]
    public void InvalidTileWallAndPaint_UseLocalizedMessages()
    {
        var previous = Language.Culture;
        try
        {
            Language.Culture = CultureInfo.GetCultureInfo("zh-Hans");
            var status = new MouseTile
            {
                Tile = new Tile { IsActive = true, Type = ushort.MaxValue, Wall = ushort.MaxValue, TileColor = byte.MaxValue }
            };
            status.TileName.ShouldBe("无效物块（65535）");
            status.WallName.ShouldBe("无效墙壁（65535）");
            status.Paint.ShouldContain("未知油漆（255）", Case.Sensitive);
        }
        finally { Language.Culture = previous; }
    }
}
