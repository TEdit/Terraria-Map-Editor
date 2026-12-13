using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.VisualTree;
using TEdit5.ViewModels.Scripting;
using TEdit5.Views.Scripting;

namespace TEdit5.Tests.Scripting;

public sealed class ScriptSyntaxTests
{
    private static Color ColorOf(TextRunProperties properties) =>
        properties.ForegroundBrush.ShouldBeAssignableTo<ISolidColorBrush>()!.Color;

    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments(".js", "const count = tile.get(0x10); // true", "const", "#569CD6", true)]
    [Arguments(".js", "if (tile.get(5)) return;", "tile", "#9CDCFE")]
    [Arguments(".js", "if (tile.get(5)) return;", "return", "#C586C0")]
    [Arguments(".js", "const value = 0b1101", "0b1101", "#B5CEA8")]
    [Arguments(".js", "var re=/abc/ig;", "/abc/ig", "#D16969")]
    [Arguments(".js", "let s = Multi; /* if\n false */", "/* if\n false */", "#6A9955")]
    [Arguments(".js", "var s = \u0060hello\n// test\u0060;", "\u0060hello\n// test\u0060", "#CE9178")]
    [Arguments(".js", "let x = 'foo\\' // bar';", "'foo\\' // bar'", "#CE9178")]
    [Arguments(".lua", "local value = nil", "local", "#569CD6", true)]
    [Arguments(".lua", "--[[ local\n print() ]] print()", "--[[ local\n print() ]]", "#6A9955")]
    [Arguments(".lua", "for a in pairs({}) do end", "pairs", "#DCDCAA")]
    [Arguments(".lua", "local x = [[--[[test\nstring]]", "[[--[[test\nstring]]", "#CE9178")]
    [Arguments(".lua", "x = 12.45e-6", "12.45e-6", "#B5CEA8")]
    [Arguments(".lua", "x = 12 -- \"incomplete", "-- \"incomplete", "#6A9955")]
    public async Task UsesTheSharedWpfDefinitions(string extension, string source, string token, string expected, bool bold = false)
    {
        var styles = ScriptSyntax.For(extension).Highlight(source, Typeface.Default, 12);
        var style = styles.Where(span => source.Substring(span.Start, span.Length) == token).ShouldHaveSingleItem();
        await Assert.That(ColorOf(style.Value)).IsEqualTo(Color.Parse(expected));
        await Assert.That(style.Value.Typeface.Weight == FontWeight.Bold).IsEqualTo(bold);
        await Assert.That(styles.Zip(styles.Skip(1)).All(pair => pair.First.Start + pair.First.Length <= pair.Second.Start)).IsTrue();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task EngineChangesRecolorTheActualLayoutWithoutEditingTextOrSelection()
    {
        var panel = new ScriptingPanel();
        var window = new Window { Content = panel, Width = 380, Height = 700 };
        try
        {
            window.Show();
            var editor = panel.FindControl<TextBox>("CodeEditor")!;
            var presenter = editor.GetVisualDescendants().OfType<ScriptTextPresenter>().ShouldHaveSingleItem();
            var model = panel.DataContext.ShouldBeOfType<ScriptingViewModel>();
            const string source = "const isTrue = true;\nlocal val = nil";
            editor.Text = source;
            editor.Focus();
            editor.SelectionStart = 0;
            editor.SelectionEnd = 5;
            window.UpdateLayout();
            await Assert.That(model.Code).IsEqualTo(source);
            await Assert.That(presenter.Text).IsEqualTo(source);
            await Assert.That(presenter.SelectionStart).IsEqualTo(editor.SelectionStart);
            await Assert.That(presenter.SelectionEnd).IsEqualTo(editor.SelectionEnd);
            await Assert.That(presenter.CaretIndex).IsEqualTo(editor.CaretIndex);
            await Assert.That(presenter.TextLayout.TextLines.Count).IsEqualTo(2);
            await Assert.That(presenter.LineHeight).IsEqualTo(17);
            Color Head(int line) => ColorOf(presenter.TextLayout.TextLines[line].TextRuns[0].Properties!);
            var keyword = Color.Parse("#569CD6");
            await Assert.That(Head(0)).IsEqualTo(keyword);
            await Assert.That(Head(1)).IsNotEqualTo(keyword);
            model.Engine = model.Languages.Single(language => language.Extension == ".lua");
            window.UpdateLayout();
            await Assert.That(presenter.Extension).IsEqualTo(".lua");
            await Assert.That(Head(0)).IsNotEqualTo(keyword);
            await Assert.That(Head(1)).IsEqualTo(keyword);
            await Assert.That(editor.SelectedText).IsEqualTo("const");
            await Assert.That(model.Code).IsEqualTo(source);
            editor.SelectedText = "local";
            window.UpdateLayout();
            await Assert.That(model.Code).StartsWith("local");
            await Assert.That(Head(0)).IsEqualTo(keyword);
            await Assert.That(presenter.CaretIndex).IsEqualTo(editor.CaretIndex);
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task LongScriptsKeepBothScrollAxesAndGutter()
    {
        var panel = new ScriptingPanel();
        var window = new Window { Content = panel, Width = 330, Height = 650 };
        try
        {
            window.Show();
            var editor = panel.FindControl<TextBox>("CodeEditor")!;
            var scroll = editor.GetVisualDescendants().OfType<ScrollViewer>().ShouldHaveSingleItem();
            editor.Text = string.Join("\n", Enumerable.Repeat("let variable = '" + new string('x', 120) + "';", 60));
            window.UpdateLayout();
            await Assert.That(scroll.Extent.Width > scroll.Viewport.Width).IsTrue();
            await Assert.That(scroll.Extent.Height > scroll.Viewport.Height).IsTrue();
            scroll.Offset = new(10, 170);
            window.UpdateLayout();
            await Assert.That(scroll.Offset.X).IsEqualTo(10);
            await Assert.That(panel.FindControl<TextBlock>("LineNumbers")!.Text).StartsWith("11");
        }
        finally { window.Close(); }
    }
}
