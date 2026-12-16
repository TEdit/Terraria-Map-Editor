using TEdit.Common.IO;
using TEdit.Terraria;
using TEdit.Terraria.TModLoader;
using TEdit5.Editor;
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Inspect;
using TEdit5.ViewModels.WorldPanels;

namespace TEdit5.Tests.Services;

public sealed class WorldDiagnosticsTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("secret-folder-");
    private string Local(string name) => Path.Combine(_root.FullName, name);
    public void Dispose() => _root.Delete(recursive: true);

    private static async Task<World> NewWorld()
    {
        var model = new NewWorldViewModel();
        model.Draft.Title = "secret-title";
        model.Draft.TilesWide = 200;
        model.Draft.TilesHigh = 450;
        model.Draft.GroundLevel = 100;
        model.Draft.RockLevel = 190;
        model.Draft.GenerateCaves = model.Draft.GenerateUnderworld = false;
        return await model.CreateAsync(null, default);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task ScanDistinguishesMissingEmptyAndInaccessibleWithoutLoggingEveryRefreshOrKeystroke()
    {
        using var session = DesktopDiagnostics.StartForTests(Local("logs"));
        var folder = _root.CreateSubdirectory("Worlds").FullName;
        var prefs = new EditorPreferences { RecentWorlds = [Local("secret-missing.wld")] };
        var explorer = new WorldExplorerViewModel(folder, Local("favorites.json"),
            new WorldCache(Local("backups"), Local("autosaves")), prefs,
            () => throw new UnauthorizedAccessException("secret-message"));
        await explorer.RefreshAsync(default);
        DesktopDiagnostics.Info("test.marker");
        await explorer.RefreshAsync(default);
        var scan = File.ReadAllLines(DesktopDiagnostics.CurrentLog).Single(line => line.Contains("world.scan "));
        scan.ShouldContain("folder=selected vanilla=empty");
        scan.ShouldContain("tmod=missing");
        scan.ShouldContain("cloud=inaccessible");
        scan.ShouldContain("recent=missing");

        var path = Path.Combine(folder, "secret-path.wld");
        await World.SaveAsync(await NewWorld(), path);
        File.Copy(path, Path.Combine(_root.CreateSubdirectory("tModLoader/Worlds").FullName, "secret-mod.wld"));
        await explorer.RefreshAsync(default);
        explorer.Search = "secret";
        explorer.Search = "secret-title";
        explorer.Search = "secret-query";
        explorer.Search = "secret-query-longer";
        explorer.Modded = true;
        var lines = File.ReadAllLines(DesktopDiagnostics.CurrentLog);
        lines.Count(line => line.Contains("world.scan ")).ShouldBe(2);
        lines.ShouldContain(line => line.Contains("vanilla=ok local=1 tmod=ok mods=1"));
        lines.Count(line => line.Contains("world.filter ")).ShouldBe(3);
        lines.ShouldContain(line => line.Contains("world.filter tab=vanilla filter=on visible=0"));
        lines.ShouldContain(line => line.Contains("world.filter tab=tmod filter=on visible=0"));
        lines.ShouldNotContain(line => line.Contains("secret"));
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task ScanCountsCloudAndRecentWithoutRecordingAccountsOrPaths()
    {
        using var session = DesktopDiagnostics.StartForTests(Local("logs"));
        var folder = _root.CreateSubdirectory("secret-cloud").FullName;
        var path = Path.Combine(folder, "secret-world.wld");
        await World.SaveAsync(await NewWorld(), path);
        var recent = Local("secret-recent.wld");
        File.Copy(path, recent);
        var explorer = new WorldExplorerViewModel(Local("Worlds"), Local("favorites.json"),
            new WorldCache(Local("backups"), Local("autosaves")),
            new EditorPreferences { RecentWorlds = [recent, path] }, () => [("secret-account", folder)]);
        await explorer.RefreshAsync(default);
        explorer.Visible.Length.ShouldBe(2);
        await explorer.RefreshAsync(new CancellationToken(canceled: true));
        var log = File.ReadAllText(DesktopDiagnostics.CurrentLog);
        log.ShouldContain("cloud=ok cloudCount=1 recent=ok recentCount=1");
        log.ShouldContain("world.scan status=cancelled");
        log.ShouldNotContain("secret");
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task OpenSaveAndAutosaveReportOutcomesWithoutFileNamesOrErrorText()
    {
        using var session = DesktopDiagnostics.StartForTests(Local("logs"));
        var prefs = new EditorPreferences { Autosave = true };
        var service = new DocumentService(prefs, Local("autosaves"), null);
        var tools = new ToolSelectionViewModel([new ArrowTool()]);
        using var shell = new MainWindowViewModel(service, tools, prefs);
        var path = Local("secret-world.wld");
        await World.SaveAsync(await NewWorld(), path);
        (await shell.LoadWorldCoreAsync(path, unattended: true)).ShouldBe(MainWindowViewModel.WorldLoadResult.Loaded);
        var doc = shell.SelectedDocument!;
        doc.MarkModified();
        (await shell.LoadWorldCoreAsync(path, unattended: true)).ShouldBe(MainWindowViewModel.WorldLoadResult.ConfirmationRequired);
        await shell.AutosaveAsync();
        await shell.AutosaveAsync();
        await shell.SaveAsync(path);
        doc.FilePath = "";
        await shell.SaveAsync(Local("secret-copy.wld"));
        TwldFile.Save(path, new TwldData { RawTag = new TagCompound { ["secret-mod"] = 1 } });
        shell.ConfirmLoad = (_, _) => Task.FromResult(false);
        (await shell.LoadWorldCoreAsync(path, unattended: false)).ShouldBe(MainWindowViewModel.WorldLoadResult.ConfirmationRequired);
        shell.SelectedDocument.ShouldBeSameAs(doc);
        (await shell.LoadWorldCoreAsync(Local("secret-missing.wld"), unattended: true)).ShouldBe(MainWindowViewModel.WorldLoadResult.Failed);
        await Assert.That(() => shell.SaveAsync(Local("missing/secret-world.wld"))).Throws<DirectoryNotFoundException>();
        var broken = new DocumentService(prefs, path, null);
        await Assert.That(() => broken.AutosaveAsync(doc, null!)).Throws<IOException>();
        var lines = File.ReadAllLines(DesktopDiagnostics.CurrentLog);
        lines.ShouldContain(line => line.Contains("world.open status=ok kind=vanilla"));
        lines.ShouldContain(line => line.Contains("world.open status=confirmation-required"));
        lines.ShouldContain(line => line.Contains("world.open status=declined"));
        lines.Count(line => line.Contains("world.open.failed exception=")).ShouldBe(1);
        lines.ShouldContain(line => line.Contains("world.save status=ok"));
        lines.ShouldContain(line => line.Contains("world.save-as status=ok"));
        lines.ShouldContain(line => line.Contains("world.save-as.failed exception=DirectoryNotFoundException"));
        lines.Count(line => line.Contains("world.autosave status=ok")).ShouldBe(1);
        lines.ShouldContain(line => line.Contains("world.autosave.failed exception="));
        lines.ShouldNotContain(line => line.Contains("secret"));
    }
}
