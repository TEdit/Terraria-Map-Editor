using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Shouldly;

namespace TEdit.Terraria.Tests.Loaders;

/// <summary>
/// Compares generated JSON metadata with what reflection finds. A member that the generator
/// cannot see, such as one added by another generator, shows up here as missing.
/// </summary>
internal static class JsonMetadataParity
{
    public static JsonSerializerOptions Reflection(JsonSerializerOptions options)
    {
        var copy = new JsonSerializerOptions(options) { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };
        copy.MakeReadOnly();
        return copy;
    }

    public static int ShouldMatchReflection(JsonSerializerContext context, params Type[] roots)
    {
        var reflection = Reflection(context.Options);
        var pending = new Stack<Type>(roots);
        var seen = new HashSet<Type>();
        int members = 0;
        while (pending.TryPop(out var type))
        {
            if (!seen.Add(type)) continue;
            var expected = reflection.GetTypeInfo(type);
            var actual = context.GetTypeInfo(type).ShouldNotBeNull($"{type} has no generated metadata");
            Describe(actual).ShouldBe(Describe(expected), type.ToString());
            members += expected.Properties.Count;
            foreach (var property in expected.Properties)
                if (property is { Get: not null } or { Set: not null }) pending.Push(property.PropertyType);
            if (expected.ElementType is { } element) pending.Push(element);
        }
        return members;
    }

    private static string[] Describe(JsonTypeInfo info) =>
    [
        $"{info.Kind} {(info.Kind == JsonTypeInfoKind.None ? info.Converter.GetType() : null)} create={info.CreateObject != null} numbers={info.NumberHandling}",
        // An ignored member has no accessors. The generator gives it the type object when nothing else uses its type.
        .. info.Properties.Select(p => p.Get == null && p.Set == null ? $"{p.Name} ignored" :
            $"{p.Name} {p.PropertyType} order={p.Order} get={p.Get != null} set={p.Set != null} " +
            $"required={p.IsRequired} extension={p.IsExtensionData} numbers={p.NumberHandling} converter={p.CustomConverter != null}")
    ];
}
