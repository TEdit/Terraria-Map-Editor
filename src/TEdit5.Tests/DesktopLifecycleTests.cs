using TUnit.Assertions.Enums;
using System.IO.Compression;
using Avalonia.Controls;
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
    [Test, TestExecutor<HeadlessExecutor>]
    public async Task DismissingEditorPromptsNeverAcceptsThem()
    {
        var owner = new Window();
        owner.Show();
        try
        {
            var pending = DialogService.ConfirmLoadAsync(owner, Language.dialog_mod_world_title, Language.dialog_mod_world_prompt);
            var prompt = DialogService.PendingEditorPrompts().ShouldHaveSingleItem();
            var id = prompt.GetType().GetProperty("id")!.GetValue(prompt).ShouldBeOfType<Guid>();
            await Assert.That(DialogService.DismissEditorPrompt(Guid.NewGuid())).IsFalse();
            await Assert.That(DialogService.DismissEditorPrompt(id)).IsTrue();
            await Assert.That(await pending).IsFalse();
            await Assert.That(DialogService.PendingEditorPrompts()).IsEmpty();
            await Assert.That(DialogService.DismissEditorPrompt(id)).IsFalse();
            var prefs = new EditorPreferences();
            var consent = DiagnosticConsent.OfferAsync(owner, prefs);
            var report = DialogService.PendingEditorPrompts().ShouldHaveSingleItem();
            var reportId = report.GetType().GetProperty("id")!.GetValue(report).ShouldBeOfType<Guid>();
            await Assert.That(DialogService.DismissEditorPrompt(reportId)).IsTrue();
            await consent;
            await Assert.That(prefs.Telemetry).IsEqualTo(-1);
            await Assert.That(DialogService.PendingEditorPrompts()).IsEmpty();
        }
        finally { owner.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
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
            await Assert.That(await model.LoadWorldCoreAsync(path, true)).IsEqualTo(MainWindowViewModel.WorldLoadResult.ConfirmationRequired);
            await Assert.That(model.SelectedDocument).IsSameReferenceAs(first);
            model.ConfirmLoad = (_, _) => Task.FromResult(false);
            await Assert.That(await model.LoadWorldCoreAsync(path, false)).IsEqualTo(MainWindowViewModel.WorldLoadResult.ConfirmationRequired);
            await Assert.That(model.SelectedDocument).IsSameReferenceAs(first);
            model.ConfirmLoad = (_, _) => Task.FromResult(true);
            await Assert.That(await model.LoadWorldCoreAsync(path, false)).IsEqualTo(MainWindowViewModel.WorldLoadResult.Loaded);
            var doc = model.SelectedDocument!;
            await Assert.That(doc).IsNotSameReferenceAs(first);
            await Assert.That(doc.World.TwldData).IsNotNull();
            await Assert.That(await model.LoadWorldCoreAsync(path + ".missing", true)).IsEqualTo(MainWindowViewModel.WorldLoadResult.Failed);
            await Assert.That(model.SelectedDocument).IsSameReferenceAs(doc);
            doc.World.Title += "2";
            await Assert.That(doc.NeedsAutosave).IsTrue();
            await Assert.That(model.HasUnsavedUserChanges).IsTrue();
            prefs.Autosave = false;
            await model.AutosaveAsync();
            await Assert.That(Directory.Exists(autosaves)).IsFalse();
            prefs.Autosave = true;
            await model.AutosaveAsync();
            await Assert.That(doc.IsModified).IsTrue();
            await Assert.That(doc.NeedsAutosave).IsFalse();
            await Assert.That(doc.FilePath).IsEqualTo(path);
            await Assert.That(File.Exists(Path.Combine(autosaves, "example.autosave"))).IsTrue();
            await Assert.That(File.Exists(Path.Combine(autosaves, "example.twld"))).IsTrue();
            await Assert.That(File.ReadAllBytes(path).AsSpan().SequenceEqual(original)).IsTrue();
            await Assert.That(File.ReadAllBytes(DocumentService.SidecarPath(path)).AsSpan().SequenceEqual(sidecar)).IsTrue();
            var copy = Path.Combine(root.FullName, "copy.wld");
            await model.SaveAsync(copy);
            await Assert.That(doc.IsModified).IsFalse();
            await Assert.That(await model.LoadWorldCoreAsync(copy, false)).IsEqualTo(MainWindowViewModel.WorldLoadResult.Loaded);
            await Assert.That(model.SelectedDocument!.World.TwldData!.RawTag["test"]).IsEqualTo(42);
        }
        finally { root.Delete(true); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task MaterialPreviewsUseTheRequestedTextureSource()
    {
        if (Environment.GetEnvironmentVariable("TEDIT_TEST_CONTENT") is { Length: > 0 } root)
        {
            await Assert.That(AppTextures.ContentDirectory).IsEqualTo(root);
            // Revalidate on this test's dispatcher so the installed catalog has
            // actually replaced the startup sample before requesting a crop.
            int generation = AppTextures.Generation;
            await AppTextures.RefreshAsync();
            await Assert.That(AppTextures.Generation > generation).IsTrue();
            await Assert.That(File.Exists(Path.Combine(AppContext.BaseDirectory, "TestTextureCache", "Vanilla.tcache"))).IsTrue();
        }
        else await Assert.That(AppTextures.ContentDirectory).IsNull();
        using var tile = await SpritePreviews.PreviewAsync("Tile", 0, -1, -1, default);
        using var item = await SpritePreviews.PreviewAsync("Item", 1, -1, -1, default);
        using var wall = await SpritePreviews.PreviewAsync("Wall", 1, -1, -1, default);
        await Assert.That(tile).IsNotNull();
        await Assert.That(item).IsNotNull();
        await Assert.That(wall).IsNotNull();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task PreviewGenerationDropsStaleCropsAndCancelledRequests()
    {
        AppTextures.Refresh();
        var pending = SpritePreviews.PreviewAsync("Tile", 1, -1, -1, CancellationToken.None);
        bool completedBeforeRefresh = pending.IsCompleted;
        AppTextures.Refresh();
        using var stale = await pending;
        if (!completedBeforeRefresh) await Assert.That(stale).IsNull();
        await Assert.That(SpritePreviews.CachedBytes).IsEqualTo(0);
        using var current = await SpritePreviews.PreviewAsync("Tile", 1, -1, -1, CancellationToken.None);
        if (current != null)
        {
            await Assert.That(current.PixelSize.Width).IsEqualTo(16);
            await Assert.That(SpritePreviews.CachedBytes).IsEqualTo(16 * 16 * 4);
        }
        await Assert.That(async () =>
            await SpritePreviews.PreviewAsync("Tile", 1, -1, -1, new CancellationToken(true))).Throws<OperationCanceledException>();
        AppTextures.Refresh();
        await Assert.That(SpritePreviews.CachedBytes).IsEqualTo(0);
    }

    [Test]
    public async Task DiagnosticBundleContainsOnlyThisSessionsReportAndLogs()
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
            await Assert.That(zip.Entries.Select(e => e.FullName)).IsEquivalentTo(new[] { "report.txt", log }, CollectionOrdering.Matching);
        }
        finally { root.Delete(true); }
    }
}
