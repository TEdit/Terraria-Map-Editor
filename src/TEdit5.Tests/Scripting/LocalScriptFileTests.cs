using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using TEdit.Properties;
using TEdit.Scripting.Execution;
using TEdit.Terraria;
using TEdit.ViewModel;
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Inspect;
using TEdit5.ViewModels.Scripting;
using TEdit5.ViewModels.WorldPanels;

namespace TEdit5.Tests.Scripting;

public sealed class LocalScriptFileTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("TEdit5-Scripts-");
    private readonly MainWindowViewModel _shell = new(new DocumentService(), new ToolSelectionViewModel([]));

    private async Task<ScriptingViewModel> Start(string extension)
    {
        var generator = new NewWorldViewModel();
        var draft = generator.Draft;
        draft.Title = "Local script test";
        draft.TilesWide = 200;
        draft.TilesHigh = 450;
        draft.GroundLevel = 100;
        draft.RockLevel = 190;
        draft.GenerateCaves = draft.GenerateUnderworld = false;
        draft.HillSize = 0;
        var world = await generator.CreateAsync(null, TestContext.Current.CancellationToken);
        _shell.ReplaceDocument(new DocumentViewModel(world, _shell.ToolSelection, _shell.ToolSelection.TilePicker));
        var vm = new ScriptingViewModel(_folder.FullName)
        {
            Document = _shell.SelectedDocument, Shell = _shell, WorldFolder = _folder.FullName
        };
        vm.Engine = vm.Languages.Single(language => language.Extension == extension);
        _shell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(_shell.SelectedDocument)) vm.Document = _shell.SelectedDocument;
        };
        return vm;
    }

    [AvaloniaTheory]
    [InlineData(".js")]
    [InlineData(".lua")]
    public async Task ScriptUsesConfiguredSteamFolderAndCopiesFilteredScriptSelection(string extension)
    {
        _shell.Preferences.SteamWorldsPath = _folder.FullName;
        var vm = await Start(extension);
        var doc = _shell.SelectedDocument!;
        doc.World.Tiles[11, 12] = new Tile { IsActive = true, Type = 1, Wall = 3 };
        doc.Selection.SetRectangle(new(5, 5), new(9, 9));
        doc.Inspection.Filter = new(new WorldQuery([new(QueryCategory.Walls, 3, "wall")]),
            false, 0, 0, FilterBackground.Normal, 0, true);
        doc.Inspection.IsFilterEnabled = true;
        SidebarTab? requested = null;
        bool onDispatcher = false;
        doc.PanelRequested += tab =>
        {
            requested = tab;
            onDispatcher = Dispatcher.UIThread.CheckAccess();
        };
        vm.Code = """
            print(tools.getSteamWorldsFolder());
            selection.set(11,12,2,3);
            tools.copySelection();
            """;
        await vm.RunAsync();
        Assert.Contains(_folder.FullName, vm.Output);
        Assert.True(onDispatcher, vm.Output);
        Assert.Equal(SidebarTab.Clipboard, requested);
        var copy = Assert.Single(doc.Schematics);
        Assert.Same(copy, doc.SelectedSchematic);
        var area = doc.Selection.SelectionArea;
        Assert.Equal((11, 12), (area.X, area.Y));
        Assert.Equal((area.Width, area.Height), (copy.Size.X, copy.Size.Y));
        Assert.False(copy.Tiles[0, 0].IsActive);
        Assert.Equal(3, copy.Tiles[0, 0].Wall);
        Assert.True(doc.World.Tiles[11, 12].IsActive);
        Assert.False(doc.IsModified);
    }

    [AvaloniaTheory]
    [InlineData(".js")]
    [InlineData(".lua")]
    public async Task FileAndPickerChangesAreLocalAndDoNotSaveOrDirtyWorld(string extension)
    {
        var vm = await Start(extension);
        string folderCheck = extension == ".js"
            ? "if (tools.getCloudWorldsFolders() == null) throw new Error('folders');"
            : "assert(type(tools.getCloudWorldsFolders()) == 'table');";
        vm.Code = folderCheck + """
            tools.setTilePickerTile(42);
            tools.setTilePickerWall(18);
            tools.setFilePath('sample.wld');
            print(tools.getFilePath());
            """;
        vm.Code += extension == ".js"
            ? "if (tools.getTilePickerTile() !== 42 || tools.getTilePickerWall() !== 18) throw new Error('pickers');"
            : "assert(tools.getTilePickerTile() == 42 and tools.getTilePickerWall() == 18);";
        vm.Code += "print('checked');";
        await vm.RunAsync();
        Assert.True(vm.Output.Contains("sample.wld") && vm.Output.Contains("checked"), vm.Output);

        Assert.Equal(42, vm.Document!.TilePicker.Tile);
        Assert.Equal(18, vm.Document.TilePicker.Wall);
        Assert.Equal("sample.wld", vm.Document.FilePath);
        Assert.False(vm.Document.IsModified);
        Assert.Empty(_folder.EnumerateFiles());
        Assert.NotNull(ScriptAccessPolicy.GetDenial(ScriptAccessProfile.McpEditing));
        Assert.NotNull(ScriptAccessPolicy.GetDenial(ScriptAccessProfile.InspectOnly));
    }

    [AvaloniaTheory]
    [InlineData(".js", "const write = tile.setType;")]
    [InlineData(".lua", "local write = tile.setType;")]
    public async Task LoadRebindsSavedMethodsToTheNewDocumentAndItsOwnHistory(string extension, string capture)
    {
        var vm = await Start(extension);
        var original = vm.Document!;
        int confirmations = 0;
        bool owned = false;
        _shell.ConfirmScript = (_, _) =>
        {
            confirmations++;
            owned = Dispatcher.UIThread.CheckAccess() && original.Operation == Language.history_script;
            return Task.FromResult(true);
        };
        vm.Code = capture + """
            write(1, 2, 3);
            tools.saveAs('fresh');
            write(1, 2, 7);
            tools.load('fresh');
            write(1, 2, 9);
            print('finished');
            """;
        await vm.RunAsync();

        Assert.True(vm.Output.Contains("finished"), vm.Output);
        Assert.Equal(1, confirmations);
        Assert.True(owned);
        Assert.NotSame(original, vm.Document);
        Assert.Same(_shell.SelectedDocument, vm.Document);
        Assert.Equal(Path.Combine(_folder.FullName, "fresh.wld"), vm.Document!.FilePath);
        Assert.Equal(7, original.World.Tiles[1, 2].Type);
        Assert.Equal(9, vm.Document.World.Tiles[1, 2].Type);
        Assert.Null(original.Operation);
        Assert.Null(vm.Document.Operation);
        Assert.True(vm.Document.IsModified);
        Assert.Single(vm.Document.UndoManager.History);
        vm.Document.NavigateHistory(0);
        Assert.Equal(3, vm.Document.World.Tiles[1, 2].Type);
        Assert.False(vm.Document.IsModified);
    }

    [AvaloniaFact]
    public async Task DeclinedOverwriteAndLoadKeepTheDocumentAndApprovedSaveUsesBackup()
    {
        var vm = await Start(".js");
        var document = vm.Document!;
        vm.Code = $"world.title = 'Saved'; tools.saveAs('copy', {document.World.Version});";
        await vm.RunAsync();
        var path = Path.Combine(_folder.FullName, "copy.wld");
        Assert.True(File.Exists(path), vm.Output);
        Assert.False(document.IsModified);
        var original = File.ReadAllBytes(path);
        int prompts = 0;
        _shell.ConfirmScript = (_, _) => { prompts++; return Task.FromResult(false); };
        vm.Code = """
            world.title = 'Not yet saved';
            if (tools.save() || tools.load('copy') || tools.load('missing')) throw new Error('unexpected success');
            print('retained');
            """;
        await vm.RunAsync();
        Assert.True(vm.Output.Contains("retained"), vm.Output);
        Assert.Equal(2, prompts);
        Assert.Same(document, vm.Document);
        Assert.True(document.IsModified);
        Assert.Equal(original, File.ReadAllBytes(path));

        _shell.ConfirmScript = (_, _) => Task.FromResult(true);
        vm.Code = "if (tools.save()) print('published');";
        await vm.RunAsync();
        Assert.True(vm.Output.Contains("published"), vm.Output);
        Assert.Equal(original, File.ReadAllBytes(path + ".TEdit"));
        Assert.False(document.IsModified);
        Assert.Null(document.Operation);
    }

    [AvaloniaFact]
    public async Task SpriteCatalogIgnoresBrowserFiltersAndRebindsAfterLoad()
    {
        var vm = await Start(".js");
        var original = vm.Document!;
        var browser = original.Inspection.GetSprites(original);
        var chest = browser.AllSheets.Single(sheet => sheet.Tile == 21);
        chest.Name = "Only in the first document";
        browser.Filter = "unmatched-test-sheet-6474093";
        Assert.Empty(browser.Sheets);
        vm.Code = """
            var place = sprites.placeByName;
            if (!tools.saveAs('fresh')) throw new Error('save');
            if (!place('Only in the first document', 2, 3)) throw new Error('filtered catalog');
            if (!tools.load('fresh')) throw new Error('load');
            if (place('Only in the first document', 2, 3)) throw new Error('stale sprite');
            if (!sprites.place(21, 0, 2, 3)) throw new Error('empty catalog');
            print('rebound');
            """;
        _shell.ConfirmScript = (_, _) => Task.FromResult(true);
        await vm.RunAsync();
        Assert.True(vm.Output.Contains("rebound"), vm.Output);
        Assert.NotSame(browser, vm.Document!.Inspection.Sprites);
        Assert.Single(vm.Document.World.Chests);
    }

    [AvaloniaFact]
    public async Task StopDuringTheShellLoadKeepsTheOriginalDocument()
    {
        var vm = await Start(".js");
        var original = vm.Document!;
        vm.Code = "tools.saveAs('first');";
        await vm.RunAsync();
        Assert.True(File.Exists(Path.Combine(_folder.FullName, "first.wld")), vm.Output);
        _shell.PropertyChanged += (_, e) =>
        {
            // The document lease moves to the busy shell before validation.
            if (e.PropertyName == nameof(_shell.IsIdle) && !_shell.IsIdle && original.Operation == null)
                vm.Stop();
        };
        vm.Code = "tools.load('first');";
        await vm.RunAsync();
        Assert.Contains(Language.scripting_cancel, vm.Output);
        Assert.Same(original, vm.Document);
        Assert.Same(original, _shell.SelectedDocument);
        Assert.Null(original.Operation);
        Assert.True(_shell.IsIdle);
    }

    [AvaloniaFact]
    public async Task NestedBatchCannotReplaceItsWorldAndInvalidFilesReleaseOperation()
    {
        var vm = await Start(".js");
        var document = vm.Document!;
        var invalidPath = Path.Combine(_folder.FullName, "invalid.wld");
        File.WriteAllBytes(invalidPath, [0, 1, 2]);
        document.Selection.SetRectangle(new(1, 1), new(1, 1));
        vm.Code = """
            if (!tools.saveAs('first')) throw new Error('save');
            var count = 0;
            batch.forEachInSelection(function(x, y) {
                if (tools.load('first')) throw new Error('nested load');
                count++;
            });
            if (count < 1 || tools.load('invalid')) throw new Error('invalid');
            tile.setType(1, 1, 3);
            print('same');
            """;
        await vm.RunAsync();
        Assert.True(vm.Output.Contains("same"), vm.Output);
        Assert.Same(document, vm.Document);
        Assert.Equal(3, document.World.Tiles[1, 1].Type);
        Assert.True(document.IsModified);
        Assert.Null(document.Operation);
    }

    public void Dispose()
    {
        _shell.Dispose();
        _folder.Delete(recursive: true);
    }
}
