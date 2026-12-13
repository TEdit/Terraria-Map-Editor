using System.IO.Compression;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using TEdit.Common.IO;
using TEdit.Properties;
using TEdit.Services;
using TEdit.Terraria.TModLoader;
using TEdit5.Editor;
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit5.ViewModels.WorldPanels;

namespace TEdit5.Tests;

public class DesktopLifecycleTests
{
    [AvaloniaFact]
    public async Task DismissingEditorPromptsNeverAcceptsThem()
    {
        var owner = new Window();
        owner.Show();
        try
        {
            var pending = DialogService.ConfirmLoadAsync(owner, Language.dialog_mod_world_title, Language.dialog_mod_world_prompt);
            var prompt = Assert.Single(DialogService.PendingEditorPrompts());
            var id = Assert.IsType<Guid>(prompt.GetType().GetProperty("id")!.GetValue(prompt));
            Assert.False(DialogService.DismissEditorPrompt(Guid.NewGuid()));
            Assert.True(DialogService.DismissEditorPrompt(id));
            Assert.False(await pending);
            Assert.Empty(DialogService.PendingEditorPrompts());
            Assert.False(DialogService.DismissEditorPrompt(id));
            var prefs = new EditorPreferences();
            var consent = DiagnosticConsent.OfferAsync(owner, prefs);
            var report = Assert.Single(DialogService.PendingEditorPrompts());
            var reportId = Assert.IsType<Guid>(report.GetType().GetProperty("id")!.GetValue(report));
            Assert.True(DialogService.DismissEditorPrompt(reportId));
            await consent;
            Assert.Equal(-1, prefs.Telemetry);
            Assert.Empty(DialogService.PendingEditorPrompts());
        }
        finally { owner.Close(); }
    }

    [AvaloniaFact]
    public async Task LoadValidationAndAutosavesProtectManualSaveAndModSidecar()
    {
        var root = Directory.CreateTempSubdirectory(nameof(DesktopLifecycleTests));
        try
        {
            string autosaves = Path.Combine(root.FullName, "autosaves");
            var prefs = new EditorPreferences();
            var service = new DocumentService(prefs, autosaves, Path.Combine(root.FullName, "backups"));
            var tools = new ToolSelectionViewModel([new ArrowTool()]);
            using var model = new MainWindowViewModel(service, tools, prefs);
            var builder = new NewWorldViewModel();
            builder.Draft.TilesWide = 200;
            builder.Draft.TilesHigh = 450;
            builder.Draft.GroundLevel = 100;
            builder.Draft.RockLevel = 190;
            var world = await builder.CreateAsync(null, CancellationToken.None);
            var first = new DocumentViewModel(world, tools, tools.TilePicker);
            model.ReplaceDocument(first);
            var path = Path.Combine(root.FullName, "example.wld");
            await model.SaveAsync(path);
            var original = File.ReadAllBytes(path);
            TwldFile.Save(path, new TwldData { RawTag = new TagCompound { ["test"] = 42 } });
            var sidecar = File.ReadAllBytes(DocumentService.SidecarPath(path));
            model.ConfirmLoad = (_, _) => throw new InvalidOperationException();
            Assert.Equal(MainWindowViewModel.WorldLoadResult.ConfirmationRequired, await model.LoadWorldCoreAsync(path, true));
            Assert.Same(first, model.SelectedDocument);
            model.ConfirmLoad = (_, _) => Task.FromResult(false);
            Assert.Equal(MainWindowViewModel.WorldLoadResult.ConfirmationRequired, await model.LoadWorldCoreAsync(path, false));
            Assert.Same(first, model.SelectedDocument);
            model.ConfirmLoad = (_, _) => Task.FromResult(true);
            Assert.Equal(MainWindowViewModel.WorldLoadResult.Loaded, await model.LoadWorldCoreAsync(path, false));
            var doc = model.SelectedDocument!;
            Assert.NotSame(first, doc);
            Assert.NotNull(doc.World.TwldData);
            Assert.Equal(MainWindowViewModel.WorldLoadResult.Failed, await model.LoadWorldCoreAsync(path + ".missing", true));
            Assert.Same(doc, model.SelectedDocument);
            doc.World.Title += "2";
            Assert.True(doc.NeedsAutosave);
            Assert.True(model.HasUnsavedUserChanges);
            prefs.Autosave = false;
            await model.AutosaveAsync();
            Assert.False(Directory.Exists(autosaves));
            prefs.Autosave = true;
            await model.AutosaveAsync();
            Assert.True(doc.IsModified);
            Assert.False(doc.NeedsAutosave);
            Assert.Equal(path, doc.FilePath);
            Assert.True(File.Exists(Path.Combine(autosaves, "example.autosave")));
            Assert.True(File.Exists(Path.Combine(autosaves, "example.twld")));
            Assert.Equal(original, File.ReadAllBytes(path));
            Assert.Equal(sidecar, File.ReadAllBytes(DocumentService.SidecarPath(path)));
            var copy = Path.Combine(root.FullName, "copy.wld");
            await model.SaveAsync(copy);
            Assert.False(doc.IsModified);
            Assert.Equal(MainWindowViewModel.WorldLoadResult.Loaded, await model.LoadWorldCoreAsync(copy, false));
            Assert.Equal(42, model.SelectedDocument!.World.TwldData!.RawTag["test"]);
        }
        finally { root.Delete(true); }
    }

    [AvaloniaFact]
    public async Task MaterialPreviewsUseTheRequestedTextureSource()
    {
        if (Environment.GetEnvironmentVariable("TEDIT_TEST_CONTENT") is { Length: > 0 } root)
        {
            Assert.Equal(root, AppTextures.ContentDirectory);
            // Revalidate on this test's dispatcher so the installed catalog has
            // actually replaced the startup sample before requesting a crop.
            int generation = AppTextures.Generation;
            await AppTextures.RefreshAsync();
            Assert.True(AppTextures.Generation > generation);
            Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, "TestTextureCache", "Vanilla.tcache")));
        }
        else Assert.Null(AppTextures.ContentDirectory);
        using var tile = await SpritePreviews.PreviewAsync("Tile", 0, -1, -1, default);
        using var item = await SpritePreviews.PreviewAsync("Item", 1, -1, -1, default);
        using var wall = await SpritePreviews.PreviewAsync("Wall", 1, -1, -1, default);
        Assert.NotNull(tile);
        Assert.NotNull(item);
        Assert.NotNull(wall);
    }

    [AvaloniaFact]
    public async Task PreviewGenerationDropsStaleCropsAndCancelledRequests()
    {
        AppTextures.Refresh();
        var pending = SpritePreviews.PreviewAsync("Tile", 1, -1, -1, CancellationToken.None);
        bool completedBeforeRefresh = pending.IsCompleted;
        AppTextures.Refresh();
        using var stale = await pending;
        if (!completedBeforeRefresh) Assert.Null(stale);
        Assert.Equal(0, SpritePreviews.CachedBytes);
        using var current = await SpritePreviews.PreviewAsync("Tile", 1, -1, -1, CancellationToken.None);
        if (current != null)
        {
            Assert.Equal(16, current.PixelSize.Width);
            Assert.Equal(16 * 16 * 4, SpritePreviews.CachedBytes);
        }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await SpritePreviews.PreviewAsync("Tile", 1, -1, -1, new CancellationToken(true)));
        AppTextures.Refresh();
        Assert.Equal(0, SpritePreviews.CachedBytes);
    }

    [Fact]
    public void DiagnosticBundleContainsOnlyThisSessionsReportAndLogs()
    {
        var root = Directory.CreateTempSubdirectory(nameof(DesktopLifecycleTests));
        try
        {
            File.WriteAllText(Path.Combine(root.FullName, "desktop.json"), "secret");
            File.WriteAllText(Path.Combine(root.FullName, "TEdit_other.0.txt"), "secret");
            string log = CrashReportSession.CurrentLogStem + ".0.txt";
            File.WriteAllText(Path.Combine(root.FullName, log), "startup");
            string destination = Path.Combine(root.FullName, "output.zip");
            CrashReportSession.SaveCurrent(destination, root.FullName, "5");
            using var zip = ZipFile.OpenRead(destination);
            Assert.Equal(new[] { "report.txt", log }, zip.Entries.Select(e => e.FullName));
        }
        finally { root.Delete(true); }
    }
}
