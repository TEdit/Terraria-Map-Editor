using System;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace TEdit5.Views;

/// <summary>Renders the formatting used in the embedded PRIVACY.md. URLs are selectable text only.</summary>
internal sealed class PrivacyPolicyView : StackPanel
{
    private static readonly FontFamily Mono = new("Cascadia Mono,Consolas,monospace");
    private static readonly IBrush PanelFill = Brush.Parse("#12808080");
    private static readonly IBrush Divider = Brush.Parse("#70808080");
    private static readonly Regex InlineMarkup = new(
        @"\*\*(?<bold>.+?)\*\*|`(?<code>[^`]+)`|\[(?<label>[^\]]+)\]\((?<url>https?://[^)]+)\)|<(?<url>https?://[^>]+)>");

    internal string Markdown { get; }

    internal PrivacyPolicyView(string markdown)
    {
        Markdown = markdown;
        Spacing = 9;
        var lines = markdown.ReplaceLineEndings("\n").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (line.StartsWith("```", StringComparison.Ordinal))
            {
                int start = ++i;
                while (i < lines.Length && lines[i] != "```") i++;
                Children.Add(new SelectableTextBlock
                {
                    Text = string.Join('\n', lines[start..i]), FontFamily = Mono, TextWrapping = TextWrapping.Wrap,
                    Padding = new Thickness(8), Background = PanelFill
                });
            }
            else if (line.StartsWith('|'))
            {
                int start = i;
                while (i + 1 < lines.Length && lines[i + 1].StartsWith('|')) i++;
                Children.Add(Table(lines[start..(i + 1)]));
            }
            else if (line.StartsWith('#'))
            {
                int level = line.IndexOf(' ');
                var heading = Paragraph(line[(level + 1)..]);
                heading.FontSize = level switch { 1 => 20, 2 => 17, _ => 15 };
                heading.FontWeight = FontWeight.SemiBold;
                heading.Margin = new Thickness(0, Children.Count == 0 ? 0 : 8, 0, 0);
                Children.Add(heading);
            }
            else if (line.StartsWith("> ", StringComparison.Ordinal))
            {
                Children.Add(new Border
                {
                    BorderThickness = new Thickness(3, 0, 0, 0), BorderBrush = Divider,
                    Background = PanelFill, Padding = new Thickness(10, 6), Child = Paragraph(line[2..])
                });
            }
            else if (line.StartsWith("- ", StringComparison.Ordinal) || Regex.IsMatch(line, @"^\d+\. "))
            {
                int space = line.IndexOf(' ');
                var item = new Grid { ColumnDefinitions = new("24,*") };
                item.Children.Add(new TextBlock { Text = line[0] == '-' ? "•" : line[..space] });
                var body = Paragraph(line[(space + 1)..]);
                Grid.SetColumn(body, 1);
                item.Children.Add(body);
                Children.Add(item);
            }
            else Children.Add(Paragraph(line));
        }
    }

    private static StackPanel Table(string[] rows)
    {
        var table = new StackPanel();
        foreach (var row in rows)
        {
            if (row.Trim('|', '-', ' ', ':').Length == 0) continue;
            var grid = new Grid { ColumnDefinitions = new("2*,3*") };
            foreach (var cell in row.Trim('|').Split('|'))
            {
                var text = Paragraph(cell.Trim());
                text.Padding = new Thickness(6);
                if (table.Children.Count == 0)
                {
                    text.FontWeight = FontWeight.SemiBold;
                    text.Background = PanelFill;
                }
                Grid.SetColumn(text, grid.Children.Count);
                grid.Children.Add(text);
            }
            table.Children.Add(new Border
            {
                BorderThickness = new Thickness(0, 0, 0, 1), BorderBrush = Divider, Child = grid
            });
        }
        return table;
    }

    private static SelectableTextBlock Paragraph(string text)
    {
        var block = new SelectableTextBlock { TextWrapping = TextWrapping.Wrap };
        var inlines = block.Inlines!;
        int offset = 0;
        foreach (Match match in InlineMarkup.Matches(text))
        {
            if (match.Index > offset) inlines.Add(new Run(text[offset..match.Index]));
            var groups = match.Groups;
            if (groups["bold"].Success)
                inlines.Add(new Run(groups["bold"].Value) { FontWeight = FontWeight.Bold });
            else if (groups["code"].Success)
                inlines.Add(new Run(groups["code"].Value) { FontFamily = Mono, Background = PanelFill });
            else if (groups["label"].Success)
            {
                inlines.Add(new Run(groups["label"].Value) { FontWeight = FontWeight.SemiBold });
                inlines.Add(new Run($" ({groups["url"].Value})"));
            }
            else inlines.Add(new Run(groups["url"].Value));
            offset = match.Index + match.Length;
        }
        if (offset < text.Length) inlines.Add(new Run(text[offset..]));
        return block;
    }
}
