using Avalonia.Controls;
using Avalonia.Headless.XUnit;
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

    [AvaloniaFact]
    public async Task FirstLocalScriptCanBrowseAndPlaceSpritesWithoutOpeningBrowserOrMcp()
    {
        using var document = NewDocument();
        Assert.Null(document.Inspection.Sprites);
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
        Assert.True(model.Output.Contains("ready"), model.Output);
        Assert.NotNull(document.Inspection.Sprites);
        Assert.Equal(3, document.World.Chests.Count);
        foreach (int x in new[] { 1, 5, 10 }) Assert.Equal(21, document.World.Tiles[x, 2].Type);
        Assert.Single(document.UndoManager.History);
        Assert.True(document.IsModified);
    }

    [AvaloniaTheory]
    [InlineData(".js", "log.print('complete')")]
    [InlineData(".lua", "log.print('complete')")]
    [InlineData(".js", "throw new Error('partial')")]
    [InlineData(".lua", "error('partial')")]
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

        Assert.Contains(ending.Contains("partial") ? "partial" : "complete", model.Output);
        Assert.Equal(3, document.World.Tiles[1, 2].Type);
        Assert.Equal(4, document.World.Tiles[2, 3].Wall);
        Assert.Equal((0, 0, 14, 23, true), Assert.Single(invalidations));
        Assert.Equal(Language.history_script, Assert.Single(document.UndoManager.History).Label);
        Assert.True(document.IsModified);
        Assert.False(model.IsRunning);
        Assert.True(model.CanRun);
        Assert.Null(document.Operation);
        document.NavigateHistory(0);
        Assert.False(document.World.Tiles[1, 2].IsActive);
        Assert.Equal(0, document.World.Tiles[2, 3].Wall);
        Assert.False(document.IsModified);
        document.NavigateHistory(1);
        Assert.Equal(3, document.World.Tiles[1, 2].Type);
        Assert.Equal(4, document.World.Tiles[2, 3].Wall);
    }

    [AvaloniaFact]
    public async Task OpeningLuaExampleDoesNotRunItAndExplicitRunUsesOnlyTheSelection()
    {
        using var document = NewDocument();
        document.Selection.SetRectangle(new(1, 1), new(3, 2));
        var model = new ScriptingViewModel { Document = document };
        await model.OpenAsync(model.Scripts.Single(file => !file.IsLocal && file.Name == "fill-selection.lua"));
        Assert.False(document.World.Tiles[1, 1].IsActive);
        using (document.TryBeginOperation("save"))
        {
            Assert.False(model.CanRun);
            await model.RunAsync();
            Assert.Equal(Language.scripting_busy, model.Output);
            Assert.False(document.World.Tiles[1, 1].IsActive);
        }
        await model.RunAsync();
        Assert.Contains("Filled 6", model.Output);
        Assert.Equal(1, document.World.Tiles[1, 1].Type);
        Assert.Equal(1, document.World.Tiles[3, 2].Type);
        Assert.False(document.World.Tiles[4, 2].IsActive);
        Assert.Single(document.UndoManager.History);
    }

    [AvaloniaFact]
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
        Assert.Contains("ready", model.Output);
        Assert.Equal((2, 3), focus);
        Assert.Contains("target", Assert.Single(document.Inspection.Results.Rows).Name);
        Assert.Same(document.SelectedSchematic, Assert.Single(document.Schematics));
        Assert.False(document.IsModified);
        Assert.Empty(document.UndoManager.History);
        model.Code = "world.title = 'changed';";
        await model.RunAsync();
        Assert.Equal("changed", document.World.Title);
        Assert.True(document.IsModified);
    }

    [AvaloniaFact]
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
            Assert.Equal(2, results.ItemCount);
            Assert.Equal(1, results.SelectedIndex);
            Assert.Equal("second", document.Inspection.CurrentResult?.Name);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task TimeoutReleasesDocumentAndStandaloneEditorCannotSave()
    {
        using var document = NewDocument();
        var model = new ScriptingViewModel
        {
            Document = document, TimeoutSeconds = 1,
            Code = "if (tools.save()) throw new Error('unexpected'); while (true) {}"
        };
        Assert.Contains(model.Api, group => group.Signatures.Contains("tools.save"));
        await model.RunAsync();
        Assert.Contains(string.Format(Language.scripting_timeout, 1000), model.Output);
        Assert.Null(document.Operation);
        Assert.False(model.IsRunning);
        Assert.False(document.IsModified);
    }

    [AvaloniaTheory]
    [InlineData(".js", "while (true) {}")]
    [InlineData(".lua", "while true do end")]
    public async Task StopButtonCancelsBusyRunWhileKeepingPartialEditsUndoable(string extension, string loop)
    {
        using var document = NewDocument();
        var panel = new ScriptingPanel { Document = document, TimeoutSeconds = 10 };
        var window = new Window { Width = 360, Height = 620, Content = panel };
        window.Show();
        try
        {
            var model = Assert.IsType<ScriptingViewModel>(panel.DataContext);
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
            Assert.True(run.IsEffectivelyEnabled);
            run.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.True(panel.IsRunning);
            Assert.Equal(.5, model.Progress);
            Assert.False(run.IsEffectivelyEnabled);
            Assert.True(stop.IsEffectivelyEnabled);
            Assert.NotNull(document.Operation);
            Assert.Null(document.TryBeginOperation("save"));
            stop.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await finished.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.Null(document.Operation);
            Assert.Contains(Language.scripting_cancel, model.Output);
            Assert.False(panel.IsRunning);
            Assert.True(run.IsEffectivelyEnabled);
            Assert.False(stop.IsEffectivelyEnabled);
            Assert.Equal(2, document.World.Tiles[0, 0].Type);
            document.NavigateHistory(0);
            Assert.False(document.World.Tiles[0, 0].IsActive);
        }
        finally { panel.Stop(); window.Close(); }
    }
}
