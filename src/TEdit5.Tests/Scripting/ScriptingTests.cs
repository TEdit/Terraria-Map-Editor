using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.VisualTree;
using TEdit.Properties;
using TEdit.Scripting;
using TEdit5.ViewModels.Scripting;
using TEdit5.Views.Scripting;

namespace TEdit5.Tests.Scripting;

public class ScriptingTests
{
    [Test]
    public async Task LocalToolsAndSaveExampleAreAvailableInTheSidebar()
    {
        using var temp = new ScriptDirectory();
        var model = new ScriptingViewModel(temp.Path);
        await Assert.That(model.Scripts).Contains(file => !file.IsLocal && file.Name == "save-all-difficulties.js");
        var tools = ScriptCompletion.Suggest("tools.", 6, out _).Select(c => c.Name).ToArray();
        foreach (var name in new[] { "setTilePickerTile", "setTilePickerWall", "setFilePath",
                     "getCloudWorldsFolders", "save", "saveAs", "load" })
            await Assert.That(tools).Contains(name);
    }

    [Test]
    public async Task EmbeddedExamplesLoadReadOnlyAndSaveToUserScripts()
    {
        using var temp = new ScriptDirectory();
        var model = new ScriptingViewModel(temp.Path);
        foreach (var language in model.Languages) string.IsNullOrWhiteSpace(language.Name).ShouldBeFalse();
        var example = model.Scripts.Where(file => file.Name == "fill-selection.lua").ShouldHaveSingleItem();
        await Assert.That(example.Path).IsNull();
        await model.OpenAsync(example);
        await Assert.That(model.Engine.Extension).IsEqualTo(".lua");
        await Assert.That(model.IsModified).IsFalse();
        await Assert.That(model.SavePath).IsNull();
        string original = model.Code;
        await Assert.That(original).IsNotEmpty();
        model.Code += "\n-- test";
        await Assert.That(model.IsModified).IsTrue();
        string path = Path.Combine(temp.Path, model.SuggestedName);
        await model.SaveAsync(path);
        await Assert.That(model.IsModified).IsFalse();
        await Assert.That(model.SavePath).IsEqualTo(path);
        await Assert.That(await File.ReadAllTextAsync(path, TestContext.Current!.Execution.CancellationToken)).IsEqualTo(model.Code);
        await model.OpenAsync(example);
        await Assert.That(model.Code).IsEqualTo(original);
        await model.OpenAsync(model.Scripts.Single(file => file.Path == path));
        await Assert.That(model.Code).EndsWith("-- test");
        model.Engine = model.Languages.Single(language => language.Extension == ".js");
        await Assert.That(model.SavePath).IsNull();
        await Assert.That(model.SuggestedName).EndsWith(".js");
        await model.OpenAsync(model.Scripts.First(file => file.Name.EndsWith(".js")));
        await Assert.That(model.Engine.Extension).IsEqualTo(".js");
        model.NewScript();
        await Assert.That(model.Code).IsEmpty();
        await Assert.That(model.IsModified).IsFalse();
    }

    [Test]
    public async Task FailedFileOperationsKeepTheDraftAndApiExportUsesSharedDocumentation()
    {
        using var temp = new ScriptDirectory();
        var model = new ScriptingViewModel(temp.Path) { Code = "// draft" };
        await Assert.That(() => model.OpenAsync(new("missing.js", Path.Combine(temp.Path, "missing.js")))).ThrowsExactly<FileNotFoundException>();
        string docs = Path.Combine(temp.Path, "API_REFERENCE.md");
        await Assert.That(() => model.SaveAsync(docs)).ThrowsExactly<InvalidDataException>();
        await Assert.That(File.Exists(docs)).IsFalse();
        await model.ExportReferenceAsync(docs);
        await Assert.That(await File.ReadAllTextAsync(docs, TestContext.Current!.Execution.CancellationToken)).IsEqualTo(ScriptApiDocGenerator.GenerateMarkdown());
        model.Refresh();
        await Assert.That(model.Scripts).DoesNotContain(file => file.Path == docs);
        model.Query = "TILE.getTileType";
        await Assert.That(model.Api.ShouldHaveSingleItem().Signatures).Contains("tile.getTileType");
        await Assert.That(model.Code).IsEqualTo("// draft");
        await Assert.That(model.IsModified).IsTrue();
        model.Code = "";
        await Assert.That(model.IsModified).IsFalse();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task SidebarTracksEditsDisablesExecutionWithoutADocumentAndSupportsDetachedClosePrompt()
    {
        var panel = new ScriptingPanel();
        var window = new Window { Content = panel, Width = 320, Height = 630 };
        window.Show();
        try
        {
            var model = panel.DataContext.ShouldBeOfType<ScriptingViewModel>();
            var editor = panel.FindControl<TextBox>("CodeEditor")!;
            var scripts = panel.FindControl<ComboBox>("Scripts")!;
            scripts.SelectedItem = model.Scripts.Single(file => file.Name == "fill-selection.lua" && !file.IsLocal);
            await Assert.That(editor.Text!).IsNotEmpty();
            window.UpdateLayout();
            await Assert.That(panel.FindControl<TextBlock>("LineNumbers")!.Text ?? string.Empty).Contains("2");
            await Assert.That(model.Engine.Extension).IsEqualTo(".lua");
            await Assert.That(panel.IsModified).IsFalse();
            editor.Text = "// draft";
            await Assert.That(panel.IsModified).IsTrue();
            await Assert.That(model.Code).IsEqualTo(editor.Text);
            var buttons = panel.GetVisualDescendants().OfType<Button>().ToArray();
            foreach (var label in new[] { Language.scripting_run, Language.scripting_stop })
                await Assert.That(buttons.Where(button => Equals(label, button.Content)).ShouldHaveSingleItem().IsEffectivelyEnabled).IsFalse();
            var api = buttons.OfType<ToggleButton>().Where(button => Equals(button.Content, Language.scripting_api)).ShouldHaveSingleItem();
            api.IsChecked = true;
            await Assert.That(model.ShowApi).IsTrue();
            window.Content = null;
            var pending = panel.ConfirmDiscardAsync(window);
            var prompt = window.OwnedWindows.ShouldHaveSingleItem();
            prompt.Close(2);
            await Assert.That(await pending).IsFalse();
            await Assert.That(model.Code).IsEqualTo("// draft");
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task CompletionReplacesOnlyTypedPrefixAndInsertsSharedModuleAndMethodNames()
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
            await Assert.That(suggestions.IsVisible).IsTrue();
            Press(Key.Tab);
            await Assert.That(editor.Text).IsEqualTo("var type = tile");
            editor.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "." });
            await Assert.That(suggestions.IsVisible).IsTrue();
            editor.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "getTileT" });
            await Assert.That(suggestions.ItemCount).IsEqualTo(1);
            Press(Key.Enter);
            await Assert.That(editor.Text).IsEqualTo("var type = tile.getTileType");
            await Assert.That(suggestions.IsVisible).IsFalse();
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
