using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Media.TextFormatting;
using Avalonia.Utilities;

namespace TEdit5.Views.Scripting;

/// <summary>Reads the flat rule sets used by TEdit's two bundled AvalonEdit definitions.</summary>
internal sealed class ScriptSyntax
{
    private static readonly Lazy<ScriptSyntax> JavaScript = new(() => new("JavaScript"));
    private static readonly Lazy<ScriptSyntax> Lua = new(() => new("Lua"));
    internal static ScriptSyntax For(string extension) => extension == ".lua" ? Lua.Value : JavaScript.Value;

    private sealed record Style(IBrush Foreground, bool Bold);
    private sealed record Rule(Style Style, string? End = null, bool Multiline = false, bool Escapes = false);
    private readonly List<Rule> _rules = [];
    private readonly Regex _matcher;

    private ScriptSyntax(string language)
    {
        using var stream = typeof(ScriptSyntax).Assembly.GetManifestResourceStream($"TEdit.Resources.{language}.xshd")!;
        var root = XElement.Load(stream);
        var ns = root.Name.Namespace;
        var colors = root.Elements(ns + "Color").ToDictionary(element => (string)element.Attribute("name")!,
            element => new Style(new ImmutableSolidColorBrush(Color.Parse((string)element.Attribute("foreground")!)),
                (string?)element.Attribute("fontWeight") == "bold"));
        var patterns = new List<string>();
        foreach (var element in root.Element(ns + "RuleSet")!.Elements())
        {
            var style = colors[(string)element.Attribute("color")!];
            var rule = new Rule(style);
            string pattern;
            switch (element.Name.LocalName)
            {
                case "Span":
                    pattern = element.Element(ns + "Begin")!.Value;
                    rule = new Rule(style,
                        element.Element(ns + "End") is { } end ? Regex.Unescape(end.Value) : string.Empty,
                        (bool?)element.Attribute("multiline") == true,
                        element.Element(ns + "RuleSet")?.Element(ns + "Span") != null);
                    break;
                case "Keywords":
                    var words = element.Elements(ns + "Word").Select(word => Regex.Escape(word.Value));
                    pattern = @"\b(?:" + string.Join('|', words) + @")\b";
                    break;
                case "Rule":
                    pattern = element.Value.Trim();
                    break;
                default: continue;
            }
            // Named groups preserve rule priority without counting captures in the XSHD expressions.
            patterns.Add($"(?<rule{_rules.Count}>{pattern})");
            _rules.Add(rule);
        }
        _matcher = new Regex(string.Join('|', patterns), RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
            TimeSpan.FromMilliseconds(100));
    }

    private static int EndOfSpan(string text, int position, Rule rule)
    {
        if (rule.End == null) return position;
        while (position < text.Length)
        {
            if (!rule.Multiline && text[position] is '\r' or '\n') return position;
            if (rule.Escapes && text[position] == '\\' && position + 1 < text.Length && text[position + 1] is not ('\r' or '\n'))
            {
                position += 2;
                continue;
            }
            if (rule.End.Length > 0 && text.AsSpan(position).StartsWith(rule.End, StringComparison.Ordinal))
                return position + rule.End.Length;
            position++;
        }
        return position;
    }

    internal IReadOnlyList<ValueSpan<TextRunProperties>> Highlight(string text, Typeface typeface, double fontSize)
    {
        var result = new List<ValueSpan<TextRunProperties>>();
        var styles = new Dictionary<Style, TextRunProperties>();
        try
        {
            int position = 0;
            while (position < text.Length && _matcher.Match(text, position) is { Success: true, Length: > 0 } match)
            {
                int index = 0;
                while (!match.Groups[index + 1].Success) index++;
                var rule = _rules[index];
                position = EndOfSpan(text, match.Index + match.Length, rule);
                if (!styles.TryGetValue(rule.Style, out var properties))
                {
                    var face = rule.Style.Bold
                        ? new Typeface(typeface.FontFamily, typeface.Style, FontWeight.Bold, typeface.Stretch)
                        : typeface;
                    properties = new GenericTextRunProperties(face, fontSize, foregroundBrush: rule.Style.Foreground);
                    styles.Add(rule.Style, properties);
                }
                result.Add(new(match.Index, position - match.Index, properties));
            }
        }
        catch (RegexMatchTimeoutException)
        {
            // An incomplete or unusually long literal must never prevent editing.
            return [];
        }
        return result;
    }
}
