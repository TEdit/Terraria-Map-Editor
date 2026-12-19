using System;
using System.Globalization;
using System.Resources;

namespace TEdit.Editor;

public static class EditorText
{
    private static readonly ResourceManager English = new("TEdit.Editor.English", typeof(EditorText).Assembly);

    public static Func<string, string?>? Resolver { get; set; }

    public static string Get(string key) =>
        Resolver?.Invoke(key) ?? English.GetString(key, CultureInfo.InvariantCulture) ?? key;
}
