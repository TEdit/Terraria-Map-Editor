using TEdit.Editor.Search;
using TEdit.Editor.Session;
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
        var world = await generator.CreateAsync(null, TestContext.Current!.Execution.CancellationToken);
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

    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments(".js")]
    [Arguments(".lua")]
    public async Task BothEnginesUseTheActiveDocumentPicker(string extension)
    {
        var vm = await Start(extension);
        var doc = vm.Document!;
        vm.Code = "tools.setTilePickerTile(2); tools.setTilePickerWall(3); tile.setType(0, 0, tools.getTilePickerTile());";
        await vm.RunAsync();
        doc.World.Tiles[0, 0].Type.ShouldBe((ushort)2);
        doc.TilePicker.Wall.ShouldBe(3);
        doc.IsModified.ShouldBeTrue();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments(".js")]
    [Arguments(".lua")]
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
        await Assert.That(vm.Output).Contains(_folder.FullName);
        await Assert.That(onDispatcher).IsTrue().Because(vm.Output);
        await Assert.That(requested).IsEqualTo(SidebarTab.Clipboard);
        var copy = doc.Schematics.ShouldHaveSingleItem();
        await Assert.That(doc.SelectedSchematic).IsSameReferenceAs(copy);
        var area = doc.Selection.SelectionArea;
        await Assert.That((area.X, area.Y)).IsEqualTo((11, 12));
        await Assert.That((copy.Size.X, copy.Size.Y)).IsEqualTo((area.Width, area.Height));
        await Assert.That(copy.Tiles[0, 0].IsActive).IsFalse();
        await Assert.That(copy.Tiles[0, 0].Wall).IsEqualTo(3);
        await Assert.That(doc.World.Tiles[11, 12].IsActive).IsTrue();
        await Assert.That(doc.IsModified).IsFalse();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments(".js")]
    [Arguments(".lua")]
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
        await Assert.That(vm.Output.Contains("sample.wld") && vm.Output.Contains("checked")).IsTrue().Because(vm.Output);

        await Assert.That(vm.Document!.TilePicker.Tile).IsEqualTo(42);
        await Assert.That(vm.Document.TilePicker.Wall).IsEqualTo(18);
        await Assert.That(vm.Document.FilePath).IsEqualTo("sample.wld");
        await Assert.That(vm.Document.IsModified).IsFalse();
        await Assert.That(_folder.EnumerateFiles()).IsEmpty();
        await Assert.That(ScriptAccessPolicy.GetDenial(ScriptAccessProfile.McpEditing)).IsNotNull();
        await Assert.That(ScriptAccessPolicy.GetDenial(ScriptAccessProfile.InspectOnly)).IsNotNull();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments(".js", "const write = tile.setType;")]
    [Arguments(".lua", "local write = tile.setType;")]
    public async Task LoadRebindsSavedMethodsToTheNewDocumentAndItsOwnHistory(string extension, string capture)
    {
        var vm = await Start(extension);
        var original = vm.Document!;
        var gate = original.Session.Operations;
        var originalRevision = gate.GetRevision(original.World)!.Value;
        var transitions = new List<bool>();
        gate.StateChanged += () => transitions.Add(gate.IsBusy);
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

        await Assert.That(vm.Output.Contains("finished")).IsTrue().Because(vm.Output);
        await Assert.That(confirmations).IsEqualTo(1);
        await Assert.That(owned).IsTrue();
        transitions.ShouldBe(new[] { true, false });
        vm.Document!.Session.Operations.ShouldBeSameAs(gate);
        gate.GetRevision(original.World).ShouldBeNull();
        gate.GetRevision(vm.Document.World)!.Value.WorldId.ShouldNotBe(originalRevision.WorldId);
        await Assert.That(vm.Document).IsNotSameReferenceAs(original);
        await Assert.That(vm.Document).IsSameReferenceAs(_shell.SelectedDocument);
        await Assert.That(vm.Document!.FilePath).IsEqualTo(Path.Combine(_folder.FullName, "fresh.wld"));
        await Assert.That(original.World.Tiles[1, 2].Type).IsEqualTo(7);
        await Assert.That(vm.Document.World.Tiles[1, 2].Type).IsEqualTo(9);
        await Assert.That(original.Operation).IsNull();
        await Assert.That(vm.Document.Operation).IsNull();
        await Assert.That(vm.Document.IsModified).IsTrue();
        await Assert.That(vm.Document.UndoManager.History).HasSingleItem();
        vm.Document.NavigateHistory(0);
        await Assert.That(vm.Document.World.Tiles[1, 2].Type).IsEqualTo(3);
        await Assert.That(vm.Document.IsModified).IsFalse();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task DeclinedOverwriteAndLoadKeepTheDocumentAndApprovedSaveUsesBackup()
    {
        var vm = await Start(".js");
        var document = vm.Document!;
        vm.Code = $"world.title = 'Saved'; tools.saveAs('copy', {document.World.Version});";
        await vm.RunAsync();
        var path = Path.Combine(_folder.FullName, "copy.wld");
        await Assert.That(File.Exists(path)).IsTrue().Because(vm.Output);
        await Assert.That(document.IsModified).IsFalse();
        var original = File.ReadAllBytes(path);
        int prompts = 0;
        _shell.ConfirmScript = (_, _) => { prompts++; return Task.FromResult(false); };
        vm.Code = """
            world.title = 'Not yet saved';
            if (tools.save() || tools.load('copy') || tools.load('missing')) throw new Error('unexpected success');
            print('retained');
            """;
        await vm.RunAsync();
        await Assert.That(vm.Output.Contains("retained")).IsTrue().Because(vm.Output);
        await Assert.That(prompts).IsEqualTo(2);
        await Assert.That(vm.Document).IsSameReferenceAs(document);
        await Assert.That(document.IsModified).IsTrue();
        await Assert.That(File.ReadAllBytes(path).AsSpan().SequenceEqual(original)).IsTrue();

        _shell.ConfirmScript = (_, _) => Task.FromResult(true);
        vm.Code = "if (tools.save()) print('published');";
        await vm.RunAsync();
        await Assert.That(vm.Output.Contains("published")).IsTrue().Because(vm.Output);
        await Assert.That(File.ReadAllBytes(path + ".TEdit").AsSpan().SequenceEqual(original)).IsTrue();
        await Assert.That(document.IsModified).IsFalse();
        await Assert.That(document.Operation).IsNull();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task ScriptSaveKeepsAPhoneWorldInItsOwnFile()
    {
        var vm = await Start(".js");
        string phone = Path.Combine(_folder.FullName, "phone.world");
        await _shell.SaveAsync(phone, new SaveTarget(0, true, WinPhone: true));
        _shell.ConfirmScript = (_, _) => Task.FromResult(true);
        vm.Code = "world.title = 'Saved'; if (tools.save()) print('published');";
        await vm.RunAsync();
        await Assert.That(vm.Output.Contains("published")).IsTrue().Because(vm.Output);
        var saved = World.LoadWorld(phone).World;
        await Assert.That(saved.IsWinPhone).IsTrue();
        await Assert.That(saved.Title).IsEqualTo("Saved");
        await Assert.That(vm.Document!.FilePath).IsEqualTo(phone);
        await Assert.That(File.Exists(phone + ".wld")).IsFalse();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task SpriteCatalogIgnoresBrowserFiltersAndRebindsAfterLoad()
    {
        var vm = await Start(".js");
        var original = vm.Document!;
        var browser = original.Inspection.GetSprites(original);
        var chest = browser.AllSheets.Single(sheet => sheet.Tile == 21);
        chest.Name = "Only in the first document";
        browser.Filter = "unmatched-test-sheet-6474093";
        await Assert.That(browser.Sheets).IsEmpty();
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
        await Assert.That(vm.Output.Contains("rebound")).IsTrue().Because(vm.Output);
        await Assert.That(vm.Document!.Inspection.Sprites).IsNotSameReferenceAs(browser);
        await Assert.That(vm.Document.World.Chests).HasSingleItem();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task StopDuringTheShellLoadKeepsTheOriginalDocument()
    {
        var vm = await Start(".js");
        var original = vm.Document!;
        vm.Code = "tools.saveAs('first');";
        await vm.RunAsync();
        await Assert.That(File.Exists(Path.Combine(_folder.FullName, "first.wld"))).IsTrue().Because(vm.Output);
        var revision = original.Session.Operations.GetRevision(original.World);
        _shell.PropertyChanged += (_, e) =>
        {
            // Cancel during validation without requiring a gap in the script lease.
            if (e.PropertyName == nameof(_shell.IsIdle) && _shell.IsRunningTask && original.Operation == Language.history_script)
                vm.Stop();
        };
        vm.Code = "tools.load('first');";
        await vm.RunAsync();
        await Assert.That(vm.Output).Contains(Language.scripting_cancel);
        await Assert.That(vm.Document).IsSameReferenceAs(original);
        await Assert.That(_shell.SelectedDocument).IsSameReferenceAs(original);
        await Assert.That(original.Session.Operations.GetRevision(original.World)).IsEqualTo(revision);
        await Assert.That(original.Operation).IsNull();
        await Assert.That(_shell.IsIdle).IsTrue();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task FailedLoadPreservesTheSessionAndRevision()
    {
        var vm = await Start(".js");
        var session = vm.Document!.Session;
        var revision = session.Operations.GetRevision(session.World);
        File.WriteAllBytes(Path.Combine(_folder.FullName, "invalid.wld"), [0, 1, 2]);
        vm.Code = "if (!tools.load('invalid')) print('retained');";
        await vm.RunAsync();
        vm.Output.ShouldContain("retained");
        vm.Document.Session.ShouldBeSameAs(session);
        session.Operations.GetRevision(session.World).ShouldBe(revision);
        session.Operations.IsBusy.ShouldBeFalse();
    }

    [Test, TestExecutor<HeadlessExecutor>]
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
        await Assert.That(vm.Output.Contains("same")).IsTrue().Because(vm.Output);
        await Assert.That(vm.Document).IsSameReferenceAs(document);
        await Assert.That(document.World.Tiles[1, 1].Type).IsEqualTo(3);
        await Assert.That(document.IsModified).IsTrue();
        await Assert.That(document.Operation).IsNull();
    }

    public void Dispose()
    {
        _shell.Dispose();
        _folder.Delete(recursive: true);
    }
}
