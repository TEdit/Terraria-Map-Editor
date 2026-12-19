using Shouldly;
using TEdit.Terraria.Objects;

namespace TEdit.Terraria.Tests;

/// <summary>
/// Frame display names in a non-English UI: game items resolve from locale data, TEdit-made labels
/// come from the application's UI resources, and identities (Name/Variety) never change.
/// </summary>
[NotInParallel]
public class FrameNameLocalizationTests : IDisposable
{
    public FrameNameLocalizationTests() => TerrariaDataStore.Reset();

    public void Dispose()
    {
        TerrariaDataStore.Reset();
        LocalizationUiLabels.Resolver = null;
    }

    private static TerrariaDataStore InitJapanese(Func<string, string?>? resolver = null) =>
        Init("ja-JP", resolver);

    private static TerrariaDataStore Init(string locale, Func<string, string?>? resolver = null)
    {
        LocalizationUiLabels.Resolver = resolver;
        return TerrariaDataStore.Initialize(locale: locale);
    }

    private static (TileProperty Tile, FrameProperty Frame) FindFrame(TerrariaDataStore store, Func<FrameProperty, bool> match)
    {
        foreach (var tile in store.Tiles)
            foreach (var frame in tile.Frames ?? [])
                if (match(frame))
                    return (tile, frame);
        throw new InvalidOperationException("frame not found");
    }

    [Test]
    public void AliasedPlatformName_UsesGameItemTranslation()
    {
        var store = InitJapanese();
        var spookyItem = store.Items.First(i => i.Name == "Spooky Wood Platform");
        var (tile, frame) = FindFrame(store, f => f.Name == "Spooky Platform");

        var display = store.GetLocalizedFrameName(tile, frame);

        display.ShouldStartWith(spookyItem.LocalizedName);
        frame.Name.ShouldBe("Spooky Platform");
    }

    [Test]
    public void NumericFrameName_FallsBackToTileName()
    {
        var store = InitJapanese();
        var trashCan = store.Tiles.First(t => t.Id == 99);
        var frame = trashCan.Frames!.First(f => f.Name == "99");

        store.GetLocalizedFrameName(trashCan, frame).ShouldStartWith(trashCan.LocalizedName);
    }

    [Test]
    public void NumericFrameName_EnglishShowsTileName()
    {
        var store = TerrariaDataStore.Initialize();
        var trashCan = store.Tiles.First(t => t.Id == 99);
        var frame = trashCan.Frames!.First(f => f.Name == "99");

        store.GetLocalizedFrameName(trashCan, frame).ShouldStartWith("Trash Can");
    }

    [Test]
    public void EnglishFrameDisplay_ExpandsDirectionsWithoutChangingIdentity()
    {
        LocalizationUiLabels.Resolver = key => key switch
        {
            "FrameText.Stair Top Landing L-R" => "Stair Top Landing Left–Right",
            _ => null
        };
        var store = TerrariaDataStore.Initialize();
        var (tile, frame) = FindFrame(store, f => f.Variety == "Stair Top Landing L-R");
        var identity = frame.ToString();

        store.GetLocalizedFrameName(tile, frame).ShouldContain("Stair Top Landing Left–Right");
        frame.Variety.ShouldBe("Stair Top Landing L-R");
        frame.ToString().ShouldBe(identity);
        store.GetLocalizedSpriteStyle("Stair Top Landing L-R").ShouldBe("Stair Top Landing Left–Right");
    }

    [Test]
    public void FrameText_TranslatesDescriptorsAndLetteredStates()
    {
        var store = InitJapanese(key => key switch
        {
            "FrameText.Stair Top Landing R" => "STL-R",
            "FrameText.On" => "ON!",
            _ => null
        });

        var (platformTile, stairFrame) = FindFrame(store, f => f.Variety == "Stair Top Landing R");
        store.GetLocalizedFrameName(platformTile, stairFrame).ShouldContain("STL-R");

        var (lanternTile, onFrame) = FindFrame(store, f => f.Variety == "B On");
        store.GetLocalizedFrameName(lanternTile, onFrame).ShouldContain("B ON!");
        onFrame.Variety.ShouldBe("B On");
    }

    [Test]
    public void FrameText_UntranslatedResourceKeepsComposedEnglishName()
    {
        // Neutral resources return the English text for untranslated keys.
        var store = InitJapanese(key => key.StartsWith(LocalizationUiLabels.FrameTextPrefix, StringComparison.Ordinal)
            ? key[LocalizationUiLabels.FrameTextPrefix.Length..]
            : null);

        var (lanternTile, onFrame) = FindFrame(store, f => f.Variety == "B On");
        store.GetLocalizedFrameName(lanternTile, onFrame).ShouldContain(": B On");
    }

    [Test]
    public void FrameText_MissingTranslationStaysEnglish()
    {
        var store = InitJapanese(_ => null);

        var (platformTile, stairFrame) = FindFrame(store, f => f.Variety == "Stair Top Landing R");
        store.GetLocalizedFrameName(platformTile, stairFrame).ShouldContain("Stair Top Landing R");
    }

    [Test]
    public void BossTrophies_ShowOnlyTheTrophyItemName()
    {
        var store = InitJapanese(key => key == "FrameText.Boss Trophy" ? "BT-LABEL" : null);
        var trophyTile = store.Tiles.First(t => t.Id == 240);
        var trophies = trophyTile.Frames!.Where(f => f.Name == "Boss Trophy").ToList();
        trophies.Count.ShouldBeGreaterThan(20);

        foreach (var frame in trophies)
        {
            var item = store.Items.FirstOrDefault(i => i.Name == frame.Variety)
                       ?? store.Items.FirstOrDefault(i => i.Name == frame.Variety + " Trophy");
            if (item == null)
                continue;

            var display = store.GetLocalizedFrameName(trophyTile, frame);
            display.ShouldBe(item.LocalizedName, $"variety \"{frame.Variety}\"");
            display.ShouldNotContain("BT-LABEL");
            frame.Name.ShouldBe("Boss Trophy");
        }
    }

    [Test]
    public void DirectItemNames_KeepTheAnchorSuffix()
    {
        var store = InitJapanese(key => key == "Anchor.Left" ? "L!" : null);
        var trophyTile = store.Tiles.First(t => t.Id == 240);
        var source = trophyTile.Frames!.First(f => f.Name == "Boss Trophy" && store.Items.Any(i => i.Name == f.Variety + " Trophy"));
        var anchoredTrophy = new FrameProperty { Name = source.Name, Variety = source.Variety, UV = source.UV, Anchor = FrameAnchor.Left };

        var (bannerTile, banner) = FindFrame(store, f => f.Name.EndsWith("Banner", StringComparison.Ordinal)
                                                         && f.Variety != null && store.Items.Any(i => i.Name == f.Variety));
        var anchoredBanner = new FrameProperty { Name = banner.Name, Variety = banner.Variety, UV = banner.UV, Anchor = FrameAnchor.Left };

        store.GetLocalizedFrameName(trophyTile, anchoredTrophy).ShouldEndWith(" [L!]");
        store.GetLocalizedFrameName(bannerTile, anchoredBanner).ShouldEndWith(" [L!]");
    }

    [Test]
    public void NaturalWallVariant_UsesThePlacingItemsTranslation()
    {
        var store = Init("zh-Hans", key => key switch
        {
            LocalizationUiLabels.WallNaturalFormat => "{0}（天然）",
            LocalizationUiLabels.WallUnusedFormat => "{0}（未使用）",
            _ => null
        });
        var wall = store.Walls.First(w => w.Name == "Ebonstone Wall (natural)");
        var item = store.Items.First(i => i.Name == "Ebonstone Wall");

        item.LocalizedName.ShouldNotBe(item.Name);
        wall.LocalizedName.ShouldStartWith(item.LocalizedName);
        wall.LocalizedName.ShouldEndWith("（天然）");
    }

    [Test]
    public void VarietySuffix_UsesFrameTextForItsBase()
    {
        var store = InitJapanese(key => key == LocalizationUiLabels.FrameTextPrefix + "Flower" ? "花" : null);
        var (tile, frame) = FindFrame(store, f => f.Variety == "Flower A");

        store.GetLocalizedFrameName(tile, frame).ShouldContain("花 A");
        frame.Variety.ShouldBe("Flower A");
    }

    [Test]
    public void VarietySuffix_ComposesBaseAndMultiWordSuffix()
    {
        var store = InitJapanese(key => key switch
        {
            "FrameText.Blue Portal" => "青色传送门",
            "FrameText.0 deg Left" => "正左",
            _ => null
        });
        var (tile, frame) = FindFrame(store, f => f.Variety == "Blue Portal 0 deg Left");

        store.GetLocalizedFrameName(tile, frame).ShouldContain("青色传送门 正左");
        frame.Variety.ShouldBe("Blue Portal 0 deg Left");
    }
}
