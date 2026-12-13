using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.VisualTree;
using TEdit5.ViewModels.Scripting;
using TEdit5.Views.Scripting;

namespace TEdit5.Tests.Scripting;

public sealed class ScriptSyntaxTests
{
    private static Color ColorOf(TextRunProperties properties) =>
        Assert.IsAssignableFrom<ISolidColorBrush>(properties.ForegroundBrush).Color;

    [AvaloniaTheory]
    [InlineData(".js", "const count = tile.get(0x10); // true", "const", "#569CD6", true)]
    [InlineData(".js", "if (tile.get(5)) return;", "tile", "#9CDCFE")]
    [InlineData(".js", "if (tile.get(5)) return;", "return", "#C586C0")]
    [InlineData(".js", "const value = 0b1101", "0b1101", "#B5CEA8")]
    [InlineData(".js", "var re=/abc/ig;", "/abc/ig", "#D16969")]
    [InlineData(".js", "let s = Multi; /* if\n false */", "/* if\n false */", "#6A9955")]
    [InlineData(".js", "var s = \u0060hello\n// test\u0060;", "\u0060hello\n// test\u0060", "#CE9178")]
    [InlineData(".js", "let x = 'foo\\' // bar';", "'foo\\' // bar'", "#CE9178")]
    [InlineData(".lua", "local value = nil", "local", "#569CD6", true)]
    [InlineData(".lua", "--[[ local\n print() ]] print()", "--[[ local\n print() ]]", "#6A9955")]
    [InlineData(".lua", "for a in pairs({}) do end", "pairs", "#DCDCAA")]
    [InlineData(".lua", "local x = [[--[[test\nstring]]", "[[--[[test\nstring]]", "#CE9178")]
    [InlineData(".lua", "x = 12.45e-6", "12.45e-6", "#B5CEA8")]
    [InlineData(".lua", "x = 12 -- \"incomplete", "-- \"incomplete", "#6A9955")]
    public void UsesTheSharedWpfDefinitions(string extension, string source, string token, string expected, bool bold = false)
    {
        var styles = ScriptSyntax.For(extension).Highlight(source, Typeface.Default, 12);
        var style = Assert.Single(styles, span => source.Substring(span.Start, span.Length) == token);
        Assert.Equal(Color.Parse(expected), ColorOf(style.Value));
        Assert.Equal(bold, style.Value.Typeface.Weight == FontWeight.Bold);
        Assert.True(styles.Zip(styles.Skip(1)).All(pair => pair.First.Start + pair.First.Length <= pair.Second.Start));
    }

    [AvaloniaFact]
    public void EngineChangesRecolorTheActualLayoutWithoutEditingTextOrSelection()
    {
        var panel = new ScriptingPanel();
        var window = new Window { Content = panel, Width = 380, Height = 700 };
        try
        {
            window.Show();
            var editor = panel.FindControl<TextBox>("CodeEditor")!;
            var presenter = Assert.Single(editor.GetVisualDescendants().OfType<ScriptTextPresenter>());
            var model = Assert.IsType<ScriptingViewModel>(panel.DataContext);
            const string source = "const isTrue = true;\nlocal val = nil";
            editor.Text = source;
            editor.Focus();
            editor.SelectionStart = 0;
            editor.SelectionEnd = 5;
            window.UpdateLayout();
            Assert.Equal(source, model.Code);
            Assert.Equal(source, presenter.Text);
            Assert.Equal(editor.SelectionStart, presenter.SelectionStart);
            Assert.Equal(editor.SelectionEnd, presenter.SelectionEnd);
            Assert.Equal(editor.CaretIndex, presenter.CaretIndex);
            Assert.Equal(2, presenter.TextLayout.TextLines.Count);
            Assert.Equal(17, presenter.LineHeight);
            Color Head(int line) => ColorOf(presenter.TextLayout.TextLines[line].TextRuns[0].Properties!);
            var keyword = Color.Parse("#569CD6");
            Assert.Equal(keyword, Head(0));
            Assert.NotEqual(keyword, Head(1));
            model.Engine = model.Languages.Single(language => language.Extension == ".lua");
            window.UpdateLayout();
            Assert.Equal(".lua", presenter.Extension);
            Assert.NotEqual(keyword, Head(0));
            Assert.Equal(keyword, Head(1));
            Assert.Equal("const", editor.SelectedText);
            Assert.Equal(source, model.Code);
            editor.SelectedText = "local";
            window.UpdateLayout();
            Assert.StartsWith("local", model.Code);
            Assert.Equal(keyword, Head(0));
            Assert.Equal(editor.CaretIndex, presenter.CaretIndex);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void LongScriptsKeepBothScrollAxesAndGutter()
    {
        var panel = new ScriptingPanel();
        var window = new Window { Content = panel, Width = 330, Height = 650 };
        try
        {
            window.Show();
            var editor = panel.FindControl<TextBox>("CodeEditor")!;
            var scroll = Assert.Single(editor.GetVisualDescendants().OfType<ScrollViewer>());
            editor.Text = string.Join("\n", Enumerable.Repeat("let variable = '" + new string('x', 120) + "';", 60));
            window.UpdateLayout();
            Assert.True(scroll.Extent.Width > scroll.Viewport.Width);
            Assert.True(scroll.Extent.Height > scroll.Viewport.Height);
            scroll.Offset = new(10, 170);
            window.UpdateLayout();
            Assert.Equal(10, scroll.Offset.X);
            Assert.StartsWith("11", panel.FindControl<TextBlock>("LineNumbers")!.Text);
        }
        finally { window.Close(); }
    }
}
