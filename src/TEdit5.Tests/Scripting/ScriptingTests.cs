using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using TEdit.Properties;
using TEdit.Scripting;
using TEdit5.ViewModels.Scripting;
using TEdit5.Views.Scripting;

namespace TEdit5.Tests.Scripting;

public class ScriptingTests
{
    [Fact]
    public void LocalToolsAndSaveExampleAreAvailableInTheSidebar()
    {
        using var temp = new ScriptDirectory();
        var model = new ScriptingViewModel(temp.Path);
        Assert.Contains(model.Scripts, file => !file.IsLocal && file.Name == "save-all-difficulties.js");
        var tools = ScriptCompletion.Suggest("tools.", 6, out _).Select(c => c.Name).ToArray();
        foreach (var name in new[] { "setTilePickerTile", "setTilePickerWall", "setFilePath",
                     "getCloudWorldsFolders", "save", "saveAs", "load" })
            Assert.Contains(name, tools);
    }

    [Fact]
    public async Task EmbeddedExamplesLoadReadOnlyAndSaveToUserScripts()
    {
        using var temp = new ScriptDirectory();
        var model = new ScriptingViewModel(temp.Path);
        Assert.All(model.Languages, language => Assert.False(string.IsNullOrWhiteSpace(language.Name)));
        var example = Assert.Single(model.Scripts, file => file.Name == "fill-selection.lua");
        Assert.Null(example.Path);
        await model.OpenAsync(example);
        Assert.Equal(".lua", model.Engine.Extension);
        Assert.False(model.IsModified);
        Assert.Null(model.SavePath);
        string original = model.Code;
        Assert.NotEmpty(original);
        model.Code += "\n-- test";
        Assert.True(model.IsModified);
        string path = Path.Combine(temp.Path, model.SuggestedName);
        await model.SaveAsync(path);
        Assert.False(model.IsModified);
        Assert.Equal(path, model.SavePath);
        Assert.Equal(model.Code, await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));
        await model.OpenAsync(example);
        Assert.Equal(original, model.Code);
        await model.OpenAsync(model.Scripts.Single(file => file.Path == path));
        Assert.EndsWith("-- test", model.Code);
        model.Engine = model.Languages.Single(language => language.Extension == ".js");
        Assert.Null(model.SavePath);
        Assert.EndsWith(".js", model.SuggestedName);
        await model.OpenAsync(model.Scripts.First(file => file.Name.EndsWith(".js")));
        Assert.Equal(".js", model.Engine.Extension);
        model.NewScript();
        Assert.Empty(model.Code);
        Assert.False(model.IsModified);
    }

    [Fact]
    public async Task FailedFileOperationsKeepTheDraftAndApiExportUsesSharedDocumentation()
    {
        using var temp = new ScriptDirectory();
        var model = new ScriptingViewModel(temp.Path) { Code = "// draft" };
        await Assert.ThrowsAsync<FileNotFoundException>(() => model.OpenAsync(new("missing.js", Path.Combine(temp.Path, "missing.js"))));
        string docs = Path.Combine(temp.Path, "API_REFERENCE.md");
        await Assert.ThrowsAsync<InvalidDataException>(() => model.SaveAsync(docs));
        Assert.False(File.Exists(docs));
        await model.ExportReferenceAsync(docs);
        Assert.Equal(ScriptApiDocGenerator.GenerateMarkdown(), await File.ReadAllTextAsync(docs, TestContext.Current.CancellationToken));
        model.Refresh();
        Assert.DoesNotContain(model.Scripts, file => file.Path == docs);
        model.Query = "TILE.getTileType";
        Assert.Contains("tile.getTileType", Assert.Single(model.Api).Signatures);
        Assert.Equal("// draft", model.Code);
        Assert.True(model.IsModified);
        model.Code = "";
        Assert.False(model.IsModified);
    }

    [AvaloniaFact]
    public async Task SidebarTracksEditsDisablesExecutionWithoutADocumentAndSupportsDetachedClosePrompt()
    {
        var panel = new ScriptingPanel();
        var window = new Window { Content = panel, Width = 320, Height = 630 };
        window.Show();
        try
        {
            var model = Assert.IsType<ScriptingViewModel>(panel.DataContext);
            var editor = panel.FindControl<TextBox>("CodeEditor")!;
            var scripts = panel.FindControl<ComboBox>("Scripts")!;
            scripts.SelectedItem = model.Scripts.Single(file => file.Name == "fill-selection.lua" && !file.IsLocal);
            Assert.NotEmpty(editor.Text!);
            window.UpdateLayout();
            Assert.Contains("2", panel.FindControl<TextBlock>("LineNumbers")!.Text ?? string.Empty);
            Assert.Equal(".lua", model.Engine.Extension);
            Assert.False(panel.IsModified);
            editor.Text = "// draft";
            Assert.True(panel.IsModified);
            Assert.Equal(editor.Text, model.Code);
            var buttons = panel.GetVisualDescendants().OfType<Button>().ToArray();
            foreach (var label in new[] { Language.scripting_run, Language.scripting_stop })
                Assert.False(Assert.Single(buttons, button => Equals(label, button.Content)).IsEffectivelyEnabled);
            var api = Assert.Single(buttons.OfType<ToggleButton>(), button => Equals(button.Content, Language.scripting_api));
            api.IsChecked = true;
            Assert.True(model.ShowApi);
            window.Content = null;
            var pending = panel.ConfirmDiscardAsync(window);
            var prompt = Assert.Single(window.OwnedWindows);
            prompt.Close(2);
            Assert.False(await pending);
            Assert.Equal("// draft", model.Code);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void CompletionReplacesOnlyTypedPrefixAndInsertsSharedModuleAndMethodNames()
    {
        var panel = new ScriptingPanel();
        var window = new Window { Content = panel, Width = 360, Height = 650 };
        window.Show();
        try
        {
            var editor = panel.FindControl<TextBox>("CodeEditor")!;
            var suggestions = panel.FindControl<ListBox>("Completions")!;
            void Press(Key key, KeyModifiers modifiers = KeyModifiers.None) => editor.RaiseEvent(
                new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers });
            editor.Focus();
            editor.Text = "var type = ti";
            editor.CaretIndex = editor.Text.Length;
            Press(Key.Space, KeyModifiers.Control);
            Assert.True(suggestions.IsVisible);
            Press(Key.Tab);
            Assert.Equal("var type = tile", editor.Text);
            editor.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "." });
            Assert.True(suggestions.IsVisible);
            editor.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "getTileT" });
            Assert.Equal(1, suggestions.ItemCount);
            Press(Key.Enter);
            Assert.Equal("var type = tile.getTileType", editor.Text);
            Assert.False(suggestions.IsVisible);
        }
        finally { window.Close(); }
    }

    private sealed class ScriptDirectory : IDisposable
    {
        private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory();
        public string Path => _directory.FullName;
        public void Dispose() => _directory.Delete(true);
    }
}
