using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using TEdit.Common.Serialization;
using TEdit.Terraria.DataModel;
using TEdit.Terraria.Objects;
using TEdit.Terraria.TModLoader;

namespace TEdit.Terraria.Loaders;

/// <summary>
/// Generated JSON metadata for the game data files. Use <see cref="Shared"/> for files in TEdit's own format.
/// <see cref="JsonSerializerContext"/>'s <c>Default</c> has no TEdit converters or naming policy.
/// </summary>
[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(List<TileProperty>))]
[JsonSerializable(typeof(List<WallProperty>))]
[JsonSerializable(typeof(List<ItemProperty>))]
[JsonSerializable(typeof(List<NpcData>))]
[JsonSerializable(typeof(List<PaintProperty>))]
[JsonSerializable(typeof(List<PrefixData>))]
[JsonSerializable(typeof(List<GlobalColorEntry>))]
[JsonSerializable(typeof(List<DyeProperty>))]
[JsonSerializable(typeof(List<SecretSeedProperty>))]
[JsonSerializable(typeof(BestiaryNpcConfiguration))]
[JsonSerializable(typeof(MorphConfiguration))]
[JsonSerializable(typeof(BackgroundStyleConfiguration))]
[JsonSerializable(typeof(SaveVersionManager))]
[JsonSerializable(typeof(ModTileOverrideFile))]
[JsonSerializable(typeof(LocalizationData))]
public sealed partial class TerrariaJsonContext : JsonSerializerContext
{
    /// <summary>Metadata bound to a copy of <see cref="TEditJsonSerializer.DefaultOptions"/>.</summary>
    public static TerrariaJsonContext Shared { get; } =
        new(new JsonSerializerOptions(TEditJsonSerializer.DefaultOptions));
}
