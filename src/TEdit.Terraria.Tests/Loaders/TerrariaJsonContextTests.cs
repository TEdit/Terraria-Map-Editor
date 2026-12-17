using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Shouldly;
using TEdit.Common;
using TEdit.Common.Serialization;
using TEdit.Geometry;
using TEdit.Terraria.DataModel;
using TEdit.Terraria.Loaders;
using TEdit.Terraria.Objects;
using TEdit.Terraria.TModLoader;

namespace TEdit.Terraria.Tests.Loaders;

public class TerrariaJsonContextTests
{
    private static readonly JsonSerializerOptions Reflection = JsonMetadataParity.Reflection(TEditJsonSerializer.DefaultOptions);

    [Test]
    public void GeneratedMetadata_MatchesReflection()
    {
        var context = TerrariaJsonContext.Shared;
        JsonMetadataParity.ShouldMatchReflection(context,
            typeof(List<TileProperty>), typeof(List<WallProperty>), typeof(List<ItemProperty>), typeof(List<NpcData>),
            typeof(List<PaintProperty>), typeof(List<PrefixData>), typeof(List<GlobalColorEntry>), typeof(List<DyeProperty>),
            typeof(List<SecretSeedProperty>), typeof(BestiaryNpcConfiguration), typeof(MorphConfiguration),
            typeof(BackgroundStyleConfiguration), typeof(SaveVersionManager), typeof(ModTileOverrideFile))
            .ShouldBeGreaterThan(100);
        JsonMetadataParity.ShouldMatchReflection(TerrariaJsonContext.Default, typeof(LocalizationData)).ShouldBeGreaterThan(5);
    }

    [Test]
    public void BundledFiles_ReadAndWriteTheSameAsWithReflection()
    {
        var context = TerrariaJsonContext.Shared;
        Check("tiles.json", context.ListTileProperty);
        Check("walls.json", context.ListWallProperty);
        Check("items.json", context.ListItemProperty);
        Check("npcs.json", context.ListNpcData);
        Check("paints.json", context.ListPaintProperty);
        Check("prefixes.json", context.ListPrefixData);
        Check("globalColors.json", context.ListGlobalColorEntry);
        Check("dyes.json", context.ListDyeProperty);
        Check("secretSeeds.json", context.ListSecretSeedProperty);
        Check("bestiaryNpcs.json", context.BestiaryNpcConfiguration);
        Check("morphBiomes.json", context.MorphConfiguration);
        Check("morphBiomes.generate.json", context.MorphConfiguration);
        Check("backgroundStyles.json", context.BackgroundStyleConfiguration);
        Check("versions.json", context.SaveVersionManager);
        Check("TileOverrides.CalamityMod.json", context.ModTileOverrideFile);
        foreach (var locale in LocalizationLoader.GetSupportedLocales())
            Check($"Localization.{locale}.json", TerrariaJsonContext.Default.LocalizationData, new JsonSerializerOptions());
    }

    private static void Check<T>(string file, JsonTypeInfo<T> generated, JsonSerializerOptions? options = null)
    {
        options = options == null ? Reflection : JsonMetadataParity.Reflection(options);
        using var stream = JsonDataLoader.GetDataStream(file);
        using var reader = new StreamReader(stream);
        var json = reader.ReadToEnd();
        var expected = JsonSerializer.Serialize(JsonSerializer.Deserialize<T>(json, options), options);
        var value = JsonSerializer.Deserialize(json, generated);
        // string.Equals, because a Shouldly difference in a file of this size is unreadable.
        string.Equals(JsonSerializer.Serialize(value, options), expected).ShouldBeTrue($"{file} loads differently");
        string.Equals(JsonSerializer.Serialize(value, generated), expected).ShouldBeTrue($"{file} saves differently");
    }

    [Test]
    public void ModTileOverrides_KeepTheirFormat()
    {
        var file = new ModTileOverrideFile
        {
            Tiles =
            {
                ["Cabinet"] = new ModTileOverride
                {
                    TextureGrid = new(16, 18), CoordinateHeights = [16, 18], TreeMode = TreeMode.Palm, FrameSize = [new(2, 3)],
                    Frames = [new() { Name = "Gold", Anchor = FrameAnchor.Bottom, SourceRect = [1, 2, 3, 4], BuffColor = TEditColor.Red }]
                }
            }
        };

        var json = JsonSerializer.Serialize(file, TerrariaJsonContext.Shared.ModTileOverrideFile);

        json.ReplaceLineEndings("\n").ShouldBe("""
            {
              "tiles": {
                "Cabinet": {
                  "textureGrid": [16,18],
                  "frameGap": [2,2],
                  "frameSize": [[2,3]
                  ],
                  "frames": [
                    {
                      "anchor": "Bottom",
                      "name": "Gold",
                      "sourceRect": [1, 2, 3, 4],
                      "buffColor": "#FF0000FF"
                    }
                  ],
                  "coordinateHeights": [16, 18],
                  "treeMode": "Palm"
                }
              }
            }
            """.ReplaceLineEndings("\n"));
        JsonSerializer.Serialize(file, Reflection).ShouldBe(json);
        var copy = JsonSerializer.Deserialize(json, TerrariaJsonContext.Shared.ModTileOverrideFile)!.Tiles["Cabinet"];
        copy.CoordinateHeights.ShouldBe([(short)16, (short)18]);
        copy.Frames![0].SourceRect.ShouldBe([1, 2, 3, 4]);
        copy.TextureGrid.ShouldBe(new Vector2Short(16, 18));
    }
}
