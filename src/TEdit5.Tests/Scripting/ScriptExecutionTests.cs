using TEdit.Editor.Search;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit.ViewModel;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Inspect;
using TEdit5.ViewModels.Scripting;
using TEdit5.Views.Inspect;
using TEdit5.Views.Scripting;

namespace TEdit5.Tests.Scripting;

public class ScriptExecutionTests
{
    private static DocumentViewModel NewDocument()
    {
        var tools = new ToolSelectionViewModel([]);
        var world = new World(14, 23, nameof(ScriptExecutionTests), 42)
        {
            Version = WorldConfiguration.CompatibleVersion,
            Tiles = new Tile[23, 14]
        };
        return new(world, tools, tools.TilePicker);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task FirstLocalScriptCanBrowseAndPlaceSpritesWithoutOpeningBrowserOrMcp()
    {
        using var document = NewDocument();
        await Assert.That(document.Inspection.Sprites).IsNull();
        var model = new ScriptingViewModel
        {
            Document = document,
            Code = """
                var sheets = sprites.listSprites();
                var chest = null;
                for (var i = 0; i < sheets.length; ++i)
                    if (sheets[i].tileId === 21) chest = sheets[i];
                if (!chest || !chest.styleCount) throw new Error('empty sprite catalog');
                if (sprites.getStyles(21)[0].width !== 2) throw new Error('missing style');
                if (!sprites.place(21, 0, 1, 2)) throw new Error('id');
                if (!sprites.placeByName(chest.name, 5, 2)) throw new Error('name');
                if (draw.placeSprite(10, 2, 21, 0, false) !== 4) throw new Error('draw');
                if (sprites.place(21, 0, 22, 13)) throw new Error('bounds');
                print('ready');
                """
        };
        await model.RunAsync();
        await Assert.That(model.Output.Contains("ready")).IsTrue().Because(model.Output);
        await Assert.That(document.Inspection.Sprites).IsNotNull();
        await Assert.That(document.World.Chests.Count).IsEqualTo(3);
        foreach (int x in new[] { 1, 5, 10 }) await Assert.That(document.World.Tiles[x, 2].Type).IsEqualTo(21);
        await Assert.That(document.UndoManager.History).HasSingleItem();
        await Assert.That(document.IsModified).IsTrue();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments(".js", "log.print('complete')")]
    [Arguments(".lua", "log.print('complete')")]
    [Arguments(".js", "throw new Error('partial')")]
    [Arguments(".lua", "error('partial')")]
    public async Task ScriptEditsFinalizeOnUiThreadAndUndoAsOneStep(string extension, string ending)
    {
        using var document = NewDocument();
        var model = new ScriptingViewModel { Document = document };
        model.Engine = model.Languages.Single(language => language.Extension == extension);
        model.Code = "tile.setType(1, 2, 3); tile.setWall(2, 3, 4); " + ending;
        var invalidations = new List<(int, int, int, int, bool)>();
        document.TilesChanged += (x, y, height, width) =>
            invalidations.Add((x, y, height, width, Dispatcher.UIThread.CheckAccess()));

        await model.RunAsync();

        await Assert.That(model.Output).Contains(ending.Contains("partial") ? "partial" : "complete");
        await Assert.That(document.World.Tiles[1, 2].Type).IsEqualTo(3);
        await Assert.That(document.World.Tiles[2, 3].Wall).IsEqualTo(4);
        await Assert.That(invalidations.ShouldHaveSingleItem()).IsEqualTo((0, 0, 14, 23, true));
        await Assert.That(document.UndoManager.History.ShouldHaveSingleItem().Label).IsEqualTo(Language.history_script);
        await Assert.That(document.IsModified).IsTrue();
        await Assert.That(model.IsRunning).IsFalse();
        await Assert.That(model.CanRun).IsTrue();
        await Assert.That(document.Operation).IsNull();
        document.NavigateHistory(0);
        await Assert.That(document.World.Tiles[1, 2].IsActive).IsFalse();
        await Assert.That(document.World.Tiles[2, 3].Wall).IsEqualTo(0);
        await Assert.That(document.IsModified).IsFalse();
        document.NavigateHistory(1);
        await Assert.That(document.World.Tiles[1, 2].Type).IsEqualTo(3);
        await Assert.That(document.World.Tiles[2, 3].Wall).IsEqualTo(4);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task OpeningLuaExampleDoesNotRunItAndExplicitRunUsesOnlyTheSelection()
    {
        using var document = NewDocument();
        document.Selection.SetRectangle(new(1, 1), new(3, 2));
        var model = new ScriptingViewModel { Document = document };
        await model.OpenAsync(model.Scripts.Single(file => !file.IsLocal && file.Name == "fill-selection.lua"));
        await Assert.That(document.World.Tiles[1, 1].IsActive).IsFalse();
        using (document.TryBeginOperation("save"))
        {
            await Assert.That(model.CanRun).IsFalse();
            await model.RunAsync();
            await Assert.That(model.Output).IsEqualTo(Language.scripting_busy);
            await Assert.That(document.World.Tiles[1, 1].IsActive).IsFalse();
        }
        await model.RunAsync();
        await Assert.That(model.Output).Contains("Filled 6");
        await Assert.That(document.World.Tiles[1, 1].Type).IsEqualTo(1);
        await Assert.That(document.World.Tiles[3, 2].Type).IsEqualTo(1);
        await Assert.That(document.World.Tiles[4, 2].IsActive).IsFalse();
        await Assert.That(document.UndoManager.History).HasSingleItem();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task SearchAndClipboardUseCapturedDocumentAndReadOnlyScriptDoesNotDirtyIt()
    {
        using var document = NewDocument();
        document.Selection.SetRectangle(new(2, 2), new(3, 3));
        (int, int)? focus = null;
        document.SetFocusHandler((x, y) => focus = (x, y));
        var model = new ScriptingViewModel
        {
            Document = document,
            Code = """
                tools.copySelection();
                finder.clear();
                finder.addResult('target', 2, 3, 'tile', 'info');
                finder.navigateFirst();
                print('ready');
                """
        };
        await model.RunAsync();
        await Assert.That(model.Output).Contains("ready");
        await Assert.That(focus).IsEqualTo((2, 3));
        await Assert.That(document.Inspection.Results.Rows.ShouldHaveSingleItem().Name).Contains("target");
        await Assert.That(document.Schematics.ShouldHaveSingleItem()).IsSameReferenceAs(document.SelectedSchematic);
        await Assert.That(document.IsModified).IsFalse();
        await Assert.That(document.UndoManager.History).IsEmpty();
        model.Code = "world.title = 'changed';";
        await model.RunAsync();
        await Assert.That(document.World.Title).IsEqualTo("changed");
        await Assert.That(document.IsModified).IsTrue();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task ReturningToCachedFindPanelShowsScriptResultsAndNavigatedRow()
    {
        using var document = NewDocument();
        var find = InspectPanelFactory.Create(SidebarTab.Find, document);
        var window = new Window { Content = find, Width = 380, Height = 700 };
        window.Show();
        try
        {
            window.Content = null;
            var model = new ScriptingViewModel
            {
                Document = document,
                Code = """
                    finder.clear();
                    finder.addResult('first', 1, 2, 'tile');
                    finder.addResult('second', 2, 3, 'tile');
                    finder.navigate(1);
                    """
            };
            await model.RunAsync();
            window.Content = find;
            window.UpdateLayout();
            var results = find.GetVisualDescendants().OfType<ListBox>().Single(list => list.ItemsSource is IEnumerable<WorldMatch>);
            await Assert.That(results.ItemCount).IsEqualTo(2);
            await Assert.That(results.SelectedIndex).IsEqualTo(1);
            await Assert.That(document.Inspection.CurrentResult?.Name).IsEqualTo("second");
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task TimeoutReleasesDocumentAndStandaloneEditorCannotSave()
    {
        using var document = NewDocument();
        var model = new ScriptingViewModel
        {
            Document = document, TimeoutSeconds = 1,
            Code = "if (tools.save()) throw new Error('unexpected'); while (true) {}"
        };
        await Assert.That(model.Api).Contains(group => group.Signatures.Contains("tools.save"));
        await model.RunAsync();
        await Assert.That(model.Output).Contains(string.Format(Language.scripting_timeout, 1000));
        await Assert.That(document.Operation).IsNull();
        await Assert.That(model.IsRunning).IsFalse();
        await Assert.That(document.IsModified).IsFalse();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments(".js", "while (true) {}")]
    [Arguments(".lua", "while true do end")]
    public async Task StopButtonCancelsBusyRunWhileKeepingPartialEditsUndoable(string extension, string loop)
    {
        using var document = NewDocument();
        var panel = new ScriptingPanel { Document = document, TimeoutSeconds = 10 };
        var window = new Window { Width = 360, Height = 620, Content = panel };
        window.Show();
        try
        {
            var model = panel.DataContext.ShouldBeOfType<ScriptingViewModel>();
            var run = panel.FindControl<Button>("RunButton")!;
            var stop = panel.FindControl<Button>("StopButton")!;
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            model.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(model.Output) && model.Output.Contains("entered")) started.TrySetResult();
                if (args.PropertyName == nameof(model.IsRunning) && !model.IsRunning) finished.TrySetResult();
            };
            model.Engine = model.Languages.Single(language => language.Extension == extension);
            model.Code = "tile.setType(0, 0, 2); log.progress(0.5); print('entered'); " + loop;
            await Assert.That(run.IsEffectivelyEnabled).IsTrue();
            run.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current!.Execution.CancellationToken);
            await Assert.That(panel.IsRunning).IsTrue();
            await Assert.That(model.Progress).IsEqualTo(.5);
            await Assert.That(run.IsEffectivelyEnabled).IsFalse();
            await Assert.That(stop.IsEffectivelyEnabled).IsTrue();
            await Assert.That(document.Operation).IsNotNull();
            await Assert.That(document.TryBeginOperation("save")).IsNull();
            stop.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await finished.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current!.Execution.CancellationToken);
            await Assert.That(document.Operation).IsNull();
            await Assert.That(model.Output).Contains(Language.scripting_cancel);
            await Assert.That(panel.IsRunning).IsFalse();
            await Assert.That(run.IsEffectivelyEnabled).IsTrue();
            await Assert.That(stop.IsEffectivelyEnabled).IsFalse();
            await Assert.That(document.World.Tiles[0, 0].Type).IsEqualTo(2);
            document.NavigateHistory(0);
            await Assert.That(document.World.Tiles[0, 0].IsActive).IsFalse();
        }
        finally { panel.Stop(); window.Close(); }
    }
}
