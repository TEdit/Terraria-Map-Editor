using System;
using System.Linq;
using TEdit.Scripting;

namespace TEdit5.ViewModels.Scripting;

public sealed record ScriptCompletion(string Name, string Signature, string Description)
{
    internal static ScriptCompletion[] Suggest(string text, int caret, out int start)
    {
        caret = Math.Clamp(caret, 0, text.Length);
        start = caret;
        while (start > 0 && char.IsLetterOrDigit(text[start - 1])) start--;
        string prefix = text[start..caret];
        if (start == 0 || text[start - 1] != '.')
            return ScriptApiMetadata.Modules.Where(module => module.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .Select(module => new ScriptCompletion(module.Name, module.Name, module.Description)).ToArray();

        int end = start - 1, word = end;
        while (word > 0 && char.IsLetterOrDigit(text[word - 1])) word--;
        string moduleName = text[word..end];
        var source = ScriptApiMetadata.Modules.FirstOrDefault(module =>
            module.Name.Equals(moduleName, StringComparison.OrdinalIgnoreCase));
        return source?.Methods.Where(method => method.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(method => new ScriptCompletion(method.Name, method.Signature, method.Description)).ToArray() ?? [];
    }
}
