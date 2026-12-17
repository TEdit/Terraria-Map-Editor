using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using TEdit5.Services.Plugins;
using TEdit5.ViewModels;

namespace TEdit5.Services;

/// <summary>
/// Generated JSON metadata for the editor's own files, in the serializer's default format.
/// The generator cannot see members that another generator adds, so declare those as partial properties.
/// </summary>
[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(EditorPreferences))]
[JsonSerializable(typeof(LayerSettings))]
[JsonSerializable(typeof(Dictionary<string, WorldViewState>))]
[JsonSerializable(typeof(Dictionary<string, bool>))]
internal sealed partial class EditorJsonContext : JsonSerializerContext;

/// <summary>House layouts are written by hand, so reading them is lenient.</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, AllowTrailingCommas = true,
    ReadCommentHandling = JsonCommentHandling.Skip, GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(HouseLayout))]
internal sealed partial class HouseLayoutJsonContext : JsonSerializerContext;
