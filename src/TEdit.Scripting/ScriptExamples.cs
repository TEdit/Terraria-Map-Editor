using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace TEdit.Scripting;

public static class ScriptExamples
{
    private const string Prefix = "TEdit.Scripting.Examples.";
    public static IEnumerable<string> Names => typeof(ScriptExamples).Assembly.GetManifestResourceNames()
        .Where(name => name.StartsWith(Prefix, StringComparison.Ordinal))
        .Select(name => name[Prefix.Length..]);

    public static Stream Open(string name) =>
        typeof(ScriptExamples).Assembly.GetManifestResourceStream(Prefix + name)
        ?? throw new FileNotFoundException(name);
}
