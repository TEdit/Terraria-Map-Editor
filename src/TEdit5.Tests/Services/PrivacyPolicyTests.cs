using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.VisualTree;
using TEdit5.Views;

namespace TEdit5.Tests.Services;

public class PrivacyPolicyTests
{
    private static string Content(TextBlock block) =>
        block.Text ?? string.Concat(block.Inlines!.OfType<Run>().Select(run => run.Text));

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task PolicyFormatsBundledTextWithoutActiveRemoteContent()
    {
        var dialog = new DiagnosticConsentDialog();
        try
        {
            dialog.Show();
            var policy = dialog.FindControl<Expander>("Policy")!;
            policy.IsExpanded = true;
            dialog.UpdateLayout();
            var view = policy.Content.ShouldBeOfType<PrivacyPolicyView>();
            var blocks = view.GetVisualDescendants().OfType<SelectableTextBlock>().ToArray();
            var text = string.Join('\n', blocks.Select(Content));
            var runs = blocks.SelectMany(b => b.Inlines!.OfType<Run>()).ToArray();
            await Assert.That(Content(blocks.First())).IsEqualTo("TEdit Privacy Policy");
            await Assert.That(blocks.First().FontSize).IsGreaterThan(blocks[1].FontSize);
            await Assert.That(runs.Any(r => r.FontWeight == FontWeight.Bold && r.Text!.Contains("no usage analytics"))).IsTrue();
            await Assert.That(runs.Single(r => r.Text == "TrackEvent").FontFamily.Name).Contains("Mono");
            await Assert.That(text).Contains(@"C:\Users\<name>\");
            await Assert.That(text).Contains("\"Telemetry\": 0");
            await Assert.That(text).Contains("https://learn.microsoft.com/azure/azure-monitor/app/app-insights-overview");
            await Assert.That(text).Contains("https://github.com/TEdit/Terraria-Map-Editor/issues");
            await Assert.That(text).DoesNotContain("**").And.DoesNotContain("`").And.DoesNotContain("|-------");
            await Assert.That(view.GetVisualDescendants().Any(v => v is Button or Image)).IsFalse();
            var table = view.Children.OfType<StackPanel>().Single();
            await Assert.That(table.Children.Count).IsEqualTo(7);
            await Assert.That(table.Children.Cast<Border>().All(b => b.Child is Grid { Children.Count: 2 })).IsTrue();
            await Assert.That(view.Children.OfType<Border>().Any(b => b.BorderThickness.Left > 0)).IsTrue();
            await Assert.That(view.Children.OfType<Grid>().Any(g => ((TextBlock)g.Children[0]).Text == "1.")).IsTrue();
        }
        finally { dialog.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments(330, 260, false)]
    [Arguments(560, 430, true)]
    public async Task PolicyWrapsAndScrollsWithoutMovingConsentButtons(int width, int height, bool configured)
    {
        var dialog = new DiagnosticConsentDialog(configured) { Width = width, Height = height };
        try
        {
            dialog.Show();
            var policy = dialog.FindControl<Expander>("Policy")!;
            var scroll = dialog.FindControl<ScrollViewer>("Body")!;
            var decline = dialog.FindControl<Button>("Decline")!;
            var start = decline.TranslatePoint(default, dialog);
            policy.IsExpanded = true;
            dialog.UpdateLayout();
            var view = policy.Content.ShouldBeOfType<PrivacyPolicyView>();
            var blocks = view.GetVisualDescendants().OfType<SelectableTextBlock>().ToArray();
            await Assert.That(scroll.Extent.Height).IsGreaterThan(scroll.Viewport.Height);
            await Assert.That(scroll.Extent.Width).IsLessThanOrEqualTo(scroll.Viewport.Width + 1);
            foreach (var block in blocks)
            {
                block.TextWrapping.ShouldBe(TextWrapping.Wrap);
                block.Bounds.Width.ShouldBeGreaterThan(0);
                var edge = block.TranslatePoint(new Point(block.Bounds.Width, 0), scroll)!.Value;
                edge.X.ShouldBeLessThanOrEqualTo(scroll.Bounds.Width + 1);
            }
            scroll.ScrollToEnd();
            dialog.UpdateLayout();
            var bottom = blocks.Last().TranslatePoint(new Point(0, blocks.Last().Bounds.Height), scroll)!.Value;
            await Assert.That(bottom.Y).IsBetween(1, scroll.Bounds.Height + 1);
            await Assert.That(decline.TranslatePoint(default, dialog)).IsEqualTo(start);
        }
        finally { dialog.Close(); }
    }
}
