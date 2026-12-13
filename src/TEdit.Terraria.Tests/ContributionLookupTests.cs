using Shouldly;
using System.Globalization;
using System.Text.Json;
using TEdit.Common.Serialization;
using TEdit.Geometry;

namespace TEdit.Terraria.Tests;

[NotInParallel]
public class ContributionLookupTests
{
    [Test]
    public void JsonVectors_UseJsonMinusEvenWithNonAsciiCultureSign()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
            culture.NumberFormat.NegativeSign = "\u2212";
            CultureInfo.CurrentCulture = culture;
            var options = new JsonSerializerOptions();
            options.Converters.Add(new Vector2Int32JsonConverter());
            var json = JsonSerializer.Serialize(new Vector2Int32(-5, 3), options);
            json.ShouldBe("[-5,3]");
            JsonSerializer.Deserialize<Vector2Int32>(json, options).X.ShouldBe(-5);
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    [Test]
    [Arguments("en-US")]
    [Arguments("de-DE")]
    public void DyeChoices_ContainExactlyDyeItemIds(string locale)
    {
        try
        {
            var store = TerrariaDataStore.Initialize(locale: locale);
            var expected = store.DyeColorById.Keys.Where(store.ItemById.ContainsKey).Order().ToArray();
            expected.ShouldNotBeEmpty();
            store.DyeItems.Keys.Order().ToArray().ShouldBe(expected);
            store.DyeItems.Keys.ShouldContain(1007); // Red Dye
            store.DyeItems.Keys.ShouldContain(1050); // Black Dye
            store.DyeItems.Keys.ShouldNotContain(1120); // Dye Vat is not wearable dye.
        }
        finally
        {
            WorldConfiguration.Reset();
            WorldConfiguration.Initialize();
        }
        WorldConfiguration.ItemLookupTable[1007].ShouldBeSameAs(TerrariaDataStore.Instance.ItemById[1007]);
    }

    [Test]
    public void ItemLookup_CoversAllLoadedItemsAndPreservesUnknownIds()
    {
        WorldConfiguration.Initialize();
        var items = WorldConfiguration.ItemProperties;
        items.ShouldNotBeEmpty();
        items.Select(item => item.Id).Distinct().Count().ShouldBe(items.Count);
        foreach (var property in items)
        {
            WorldConfiguration.ItemLookupTable[property.Id].ShouldBeSameAs(property);
            var item = new Item { NetId = property.Id };
            item.NetId.ShouldBe(property.Id);
        }
        new Item { NetId = int.MaxValue }.NetId.ShouldBe(int.MaxValue);
    }
}
