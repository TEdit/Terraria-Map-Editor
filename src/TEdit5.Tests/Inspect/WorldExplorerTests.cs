using System.IO.Compression;
using TUnit.Assertions.Enums;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TEdit.Common;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit5.Controls;
using TEdit5.Services;
using TEdit5.ViewModels.Inspect;
using TEdit5.ViewModels.WorldPanels;
using TEdit5.Views.Inspect;

namespace TEdit5.Tests.Inspect;

public class WorldExplorerTests : IDisposable
{
    // macOS temp paths can start at /var or /tmp, both links into /private.
    // Give recovery fixtures a physical path so cache deletion guards still apply.
    private readonly DirectoryInfo _root = PhysicalDirectory(Directory.CreateTempSubdirectory("TEdit5-explorer-"));

    private static DirectoryInfo PhysicalDirectory(DirectoryInfo directory)
    {
        if (directory.Parent is not { } parent) return directory;
        var path = new DirectoryInfo(Path.Combine(PhysicalDirectory(parent).FullName, directory.Name));
        return path.ResolveLinkTarget(returnFinalTarget: true) as DirectoryInfo ?? path;
    }

    private string Worlds => _root.CreateSubdirectory("Worlds").FullName;
    private string Mods => _root.CreateSubdirectory("tModLoader/Worlds").FullName;
    private string Favorites => Path.Combine(_root.FullName, "settings", "favorites.json");
    private string Backups => _root.CreateSubdirectory("backups").FullName;
    private string Autosaves => _root.CreateSubdirectory("autosave").FullName;
    private WorldExplorerViewModel Explore(string folder) => new(folder, Favorites, new WorldCache(Backups, Autosaves));

    public void Dispose() => _root.Delete(recursive: true);

    private static string Fixture(string folder, string name)
    {
        string path = Path.Combine(folder, name);
        File.WriteAllBytes(path, [1, 2, 3]);
        return path;
    }

    [Test]
    public async Task CacheDiscoverySeparatesModdedPairsAndFindsPhoneAndOrphanWorlds()
    {
        string phone = Fixture(Worlds, "a.b.world");
        Fixture(Worlds, "a.b.world.TEdit.2");
        Fixture(Mods, "a.b.wld");
        Fixture(Mods, "a.b.twld");
        var cached = Fixture(Backups, "a.b.20260201235959.wld");
        var manual = Fixture(Backups, "a.b.202602020000001234567.wld");
        Fixture(Backups, "a.b.202602020000001234567.twld");
        var autosave = Fixture(Autosaves, "a.b.autosave");
        var missing = Fixture(Autosaves, "newworld-301.autosave");
        var explorer = Explore(Worlds);
        await explorer.RefreshAsync(default);
        await Assert.That(explorer.Error).IsNull();
        await Assert.That(explorer.HasCache).IsTrue();
        await Assert.That(explorer.Visible.Length).IsEqualTo(2);
        var local = explorer.Visible.Single(w => !w.IsMissing);
        await Assert.That(local.FilePath).IsEqualTo(phone);
        await Assert.That(local.Backups.Count).IsEqualTo(3);
        await Assert.That(local.Backups).Contains(b => b.FilePath == cached);
        await Assert.That(local.Backups).Contains(b => b.FilePath == autosave && b.IsAutosave);
        var orphan = explorer.Visible.Single(w => w.IsMissing);
        await Assert.That(orphan.Backups.ShouldHaveSingleItem().FilePath).IsEqualTo(missing);
        explorer.Modded = true;
        var modded = explorer.Visible.ShouldHaveSingleItem();
        var backup = modded.Backups.ShouldHaveSingleItem();
        await Assert.That(backup.FilePath).IsEqualTo(manual);
        await Assert.That(explorer.BackupPrompt(backup)).Contains(DocumentService.SidecarPath(manual));
        explorer.SelectedWorld = modded;
        explorer.DeleteConfirmedBackup(backup);
        await Assert.That(File.Exists(manual)).IsFalse();
        await Assert.That(File.Exists(DocumentService.SidecarPath(manual))).IsFalse();
        await Assert.That(File.Exists(cached)).IsTrue();
        await Assert.That(File.Exists(Path.Combine(Mods, "a.b.twld"))).IsTrue();
    }

    [Test]
    public async Task CacheCleanupRequiresLocalizedConfirmationAndOnlyRemovesGeneratedFiles()
    {
        string[] generated =
        [
            Fixture(Backups, "one.20261212000102.wld"),
            Fixture(Backups, "one.20261212000102.twld"),
            Fixture(Backups, "two.202612120001029876543.wld"),
            Fixture(Autosaves, "two.autosave"),
            Fixture(Autosaves, "two.twld")
        ];
        string[] kept =
        [
            Fixture(Worlds, "one.wld"), Fixture(Worlds, "one.wld.bak"), Fixture(Worlds, "one.wld.TEdit"),
            Fixture(Worlds, "one.20261212000102.wld"), Fixture(Backups, "one.wld"),
            Fixture(Backups, "one.20260230000000.wld"), Fixture(Backups, "one.20261212000102.wld.bak"),
            Fixture(Backups, "one.202612120001029.wld"), Fixture(Backups, "one.2026121200010212345678.wld"),
            Fixture(Backups, "one.20261212000102.world"), Fixture(Backups, "unrelated.autosave"),
            Fixture(Backups, "orphan.20261212000102.twld"), Fixture(Autosaves, "orphan.twld"),
            Fixture(Autosaves, "old.autosave.tmp"), Fixture(Autosaves, "original.wld"),
            Fixture(Autosaves, "original.twld"), Fixture(Autosaves, "original.autosave"),
            Fixture(Autosaves, "settings.json"), Fixture(_root.CreateSubdirectory("autosave/nested").FullName, "nested.autosave")
        ];
        var explorer = Explore(Worlds);
        await explorer.RefreshAsync(default);
        explorer.ToggleFavorite(explorer.Visible.First(w => !w.IsMissing));
        var favorites = File.ReadAllBytes(Favorites);
        string? prompt = null;
        await Assert.That(await explorer.ClearCacheAsync(message => { prompt = message; return Task.FromResult(false); }, default)).IsNull();
        var expected = string.Format(Language.ResourceManager.GetString("dialog_clear_desktop_cache_prompt", Language.Culture)!,
            generated.Length, FilePathUtility.FormatFileSize(15));
        await Assert.That(prompt).IsEqualTo(expected);
        foreach (var p in generated) File.Exists(p).ShouldBeTrue();
        await Assert.That(await explorer.ClearCacheAsync(_ => Task.FromResult(true), new CancellationToken(true))).IsNull();
        foreach (var p in generated) File.Exists(p).ShouldBeTrue();
        var result = await explorer.ClearCacheAsync(_ => Task.FromResult(true), default);
        await Assert.That(result).IsEqualTo(string.Format(Language.dialog_cache_cleared_result, generated.Length, FilePathUtility.FormatFileSize(15)));
        foreach (var p in generated) File.Exists(p).ShouldBeFalse();
        foreach (var p in kept) File.ReadAllBytes(p).ShouldBe(new byte[] { 1, 2, 3 });
        await Assert.That(File.ReadAllBytes(Favorites).AsSpan().SequenceEqual(favorites)).IsTrue();
        await Assert.That(explorer.HasCache).IsFalse();
        await Assert.That(explorer.IsLoading).IsFalse();
    }

    [Test]
    public async Task ChangesDuringConfirmationPreserveTheEntireAffectedPairAndNewFiles()
    {
        var autosave = Fixture(Autosaves, "pair.autosave");
        var sidecar = Fixture(Autosaves, "pair.twld");
        var explorer = Explore(Worlds);
        await explorer.RefreshAsync(default);
        var result = await explorer.ClearCacheAsync(message =>
        {
            File.AppendAllText(sidecar, "changed");
            Fixture(Autosaves, "added.autosave");
            return Task.FromResult(true);
        }, default);
        await Assert.That(result).Contains(string.Format(Language.dialog_cache_cleared_failed, 2));
        await Assert.That(File.Exists(autosave)).IsTrue();
        await Assert.That(File.Exists(sidecar)).IsTrue();
        await Assert.That(File.Exists(Path.Combine(Autosaves, "added.autosave"))).IsTrue();
        await Assert.That(explorer.HasCache).IsTrue();
    }

    [Test]
    public async Task SymlinksInCacheFilesAndDirectoryAncestorsAreExcluded()
    {
        string real = Fixture(Worlds, "protected.autosave");
        string link = Path.Combine(Autosaves, "link.autosave");
        string linkedFolder = Path.Combine(_root.FullName, "linked");
        try
        {
            File.CreateSymbolicLink(link, real);
            Directory.CreateSymbolicLink(linkedFolder, _root.FullName + Path.DirectorySeparatorChar + "Worlds");
        }
        catch (UnauthorizedAccessException)
        {
            Skip.Test("The test user cannot create symbolic links.");
        }
        var directory = Directory.CreateDirectory(Path.Combine(Worlds, "folder"));
        var nested = Fixture(directory.FullName, "nested.autosave");
        var alias = new DirectoryInfo(Path.Combine(linkedFolder, "folder"));
        await Assert.That(new WorldCache(Backups, alias.FullName).Scan(default)).IsEmpty();
        var physical = PhysicalDirectory(alias);
        var entry = new WorldCache(Backups, physical.FullName).Scan(default).ShouldHaveSingleItem();
        await Assert.That(entry.World.Path).IsEqualTo(nested, OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var explorer = Explore(Worlds);
        await explorer.RefreshAsync(default);
        await Assert.That(explorer.HasCache).IsFalse();
        await Assert.That(await explorer.ClearCacheAsync(_ => throw new InvalidOperationException("Empty cache prompted"), default)).IsNull();
        await Assert.That(File.Exists(real)).IsTrue();
        await Assert.That(File.Exists(nested)).IsTrue();
        await Assert.That(new FileInfo(link).LinkTarget).IsNotNull();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task LinkedHomeShowsVanillaAndModdedWorldsAndAllowsPreview()
    {
        // Bazzite and other Fedora Atomic desktops expose /home through /var/home.
        var home = Path.Combine(_root.FullName, "home");
        var physical = _root.CreateSubdirectory("var/home");
        try { Directory.CreateSymbolicLink(home, physical.FullName); }
        catch (UnauthorizedAccessException) { Skip.Test("The test user cannot create symbolic links."); }
        var terraria = Path.Combine(home, "player", ".local", "share", "Terraria");
        var vanilla = Directory.CreateDirectory(Path.Combine(terraria, "Worlds")).FullName;
        var mods = Directory.CreateDirectory(Path.Combine(terraria, "tModLoader", "Worlds")).FullName;
        var path = Path.Combine(vanilla, "local.wld");
        var model = new NewWorldViewModel();
        var draft = model.Draft;
        draft.Title = "Local world";
        draft.TilesWide = 200;
        draft.TilesHigh = 450;
        draft.GroundLevel = 100;
        draft.RockLevel = 190;
        draft.GenerateCaves = draft.GenerateUnderworld = false;
        draft.HillSize = 0;
        await World.SaveAsync(await model.CreateAsync(null, default), path);
        File.CreateSymbolicLink(Path.Combine(vanilla, "alias.wld"), path);
        var modPath = Path.Combine(mods, "CalamitySmall.wld");
        var fixture = Path.Combine(AppContext.BaseDirectory, "WorldFiles", "CalamitySmall");
        using (var archive = ZipFile.OpenRead(fixture + ".wld.zip"))
            archive.Entries.Single().ExtractToFile(modPath);
        File.Copy(fixture + ".twld", Path.ChangeExtension(modPath, ".twld"));

        var explorer = Explore(vanilla);
        var dialog = new WorldExplorerDialog(explorer);
        var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        explorer.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(explorer.IsLoading) && !explorer.IsLoading) loaded.TrySetResult();
        };
        try
        {
            dialog.Show();
            await loaded.Task.WaitAsync(TimeSpan.FromSeconds(15));
            var list = dialog.FindControl<ListBox>("WorldList")!;
            void CheckRow(string expected)
            {
                Dispatcher.UIThread.RunJobs();
                dialog.UpdateLayout();
                explorer.Error.ShouldBeNull();
                explorer.IsEmpty.ShouldBeFalse();
                var world = explorer.Visible.ShouldHaveSingleItem();
                world.FilePath.ShouldBe(expected);
                world.IsCorrupt.ShouldBeFalse();
                var row = list.ContainerFromIndex(0).ShouldNotBeNull();
                row.IsEffectivelyVisible.ShouldBeTrue();
                row.Bounds.Height.ShouldBeGreaterThan(0);
                row.GetVisualDescendants().OfType<TextBlock>().ShouldContain(t => t.Text == world.Title);
                list.SelectedIndex = 0;
                dialog.FindControl<Button>("OpenButton")!.IsEnabled.ShouldBeTrue();
            }
            CheckRow(path);
            await explorer.GeneratePreviewAsync(path);
            explorer.PreviewWorld?.Title.ShouldBe("Local world");
            explorer.ClearPreview();
            dialog.GetVisualDescendants().OfType<RadioButton>()
                .Single(b => Equals(b.Content, Language.world_explorer_tab_tmodloader)).IsChecked = true;
            CheckRow(modPath);
            explorer.Search = "CalamitySmall";
            CheckRow(modPath);
            await explorer.RefreshAsync(new CancellationToken(canceled: true));
            CheckRow(modPath);
        }
        finally { dialog.Close(); }
    }

    [Test]
    public async Task ManualBackupPreservesPairedModDataAndDeletesOnlyTheConfirmedGeneration()
    {
        var file = Fixture(Mods, "mod.wld");
        var sidecar = Fixture(Mods, "mod.twld");
        File.AppendAllText(sidecar, "sidecar");
        var explorer = Explore(Mods);
        await explorer.RefreshAsync(default);
        var world = explorer.Visible.ShouldHaveSingleItem();
        await explorer.CreateBackupAsync(world);
        await Assert.That(explorer.Error).IsNull();
        await Assert.That(world.Backups.Count).IsEqualTo(2);
        foreach (var backup in world.Backups)
        {
            await Assert.That(File.ReadAllBytes(DocumentService.SidecarPath(backup.FilePath)).AsSpan().SequenceEqual(File.ReadAllBytes(sidecar))).IsTrue();
            await Assert.That(explorer.BackupPrompt(backup)).Contains(DocumentService.SidecarPath(backup.FilePath));
        }
        explorer.DeleteConfirmedBackup(world.Backups.Single(b => b.IsTEditBackup));
        await Assert.That(File.Exists(sidecar + ".TEdit")).IsFalse();
        await Assert.That(File.Exists(sidecar + ".bak")).IsTrue();
        await Assert.That(File.Exists(file)).IsTrue();
        await Assert.That(File.Exists(sidecar)).IsTrue();
    }

    [Test]
    public async Task ReadsHeadersAndKeepsFavoritesSeparateFromWorldSaves()
    {
        var model = new NewWorldViewModel();
        var draft = model.Draft;
        draft.Title = "Explorer test";
        draft.TilesWide = 200;
        draft.TilesHigh = 450;
        draft.GroundLevel = 100;
        draft.RockLevel = 190;
        draft.GenerateCaves = draft.GenerateUnderworld = false;
        draft.HillSize = 0;
        var world = await model.CreateAsync(null, CancellationToken.None);
        var path = Path.Combine(Worlds, "test-save.wld");
        await World.SaveAsync(world, path);
        var original = File.ReadAllBytes(path);
        var modified = File.GetLastWriteTimeUtc(path);
        File.WriteAllBytes(Path.Combine(Worlds, "broken.wld"), [1, 2]);
        File.Copy(path, Path.Combine(Mods, "test-save.wld"));
        File.Copy(path, Path.Combine(Worlds, "modded.wld"));
        File.WriteAllBytes(Path.Combine(Worlds, "modded.twld"), []);

        var explorer = Explore(Worlds);
        await explorer.RefreshAsync(CancellationToken.None);
        await Assert.That(explorer.Error).IsNull();
        await Assert.That(explorer.Visible.Length).IsEqualTo(2);
        await Assert.That(explorer.Visible).HasSingleItem(w => w.IsCorrupt);
        explorer.Search = "ExploRer teSt";
        var entry = explorer.Visible.ShouldHaveSingleItem();
        await Assert.That(entry.Title).IsEqualTo("Explorer test");
        await Assert.That(entry.IsCorrupt).IsFalse();
        await Assert.That((entry.TilesWide, entry.TilesHigh)).IsEqualTo((200, 450));
        await Assert.That(entry.Version).IsEqualTo(world.Version);
        await Assert.That(entry.LastModified).IsEqualTo(modified);
        await Assert.That(entry.FileSizeBytes).IsEqualTo(original.LongLength);
        await Assert.That(entry.IsFavorite).IsFalse();
        explorer.ToggleFavorite(entry);
        await Assert.That(entry.IsFavorite).IsTrue();
        await Assert.That(File.Exists(Favorites)).IsTrue();
        await Assert.That(File.ReadAllBytes(path).AsSpan().SequenceEqual(original)).IsTrue();
        await Assert.That(File.GetLastWriteTimeUtc(path)).IsEqualTo(modified);

        explorer = Explore(Mods);
        await explorer.RefreshAsync(CancellationToken.None);
        await Assert.That(explorer.Modded).IsTrue();
        await Assert.That(explorer.Visible.Length).IsEqualTo(2);
        explorer.Search = "test-SAVE";
        await Assert.That(explorer.Visible.ShouldHaveSingleItem().IsFavorite).IsFalse();
        explorer.Modded = false;
        explorer.Search = "";
        await Assert.That(explorer.Visible[0].IsFavorite).IsTrue();
        await Assert.That(explorer.Visible[0].FilePath).IsEqualTo(path);
    }

    [Test]
    public async Task AssociatesOnlyWorldBackupsFromTheSameFolderAndSurvivesCancellation()
    {
        var file = Path.Combine(Mods, "orphan.wld");
        foreach (string suffix in new[] { ".bak", ".bak2", ".TEdit", ".TEdit.2", ".autosave", ".tmp", ".TEditSch", ".TEdit.abc" })
            File.WriteAllBytes(file + suffix, [1]);
        var explorer = Explore(Worlds);
        await explorer.RefreshAsync(new CancellationToken(canceled: true));
        await Assert.That(explorer.IsLoading).IsFalse();
        await Assert.That(explorer.IsEmpty).IsTrue();
        await explorer.RefreshAsync(CancellationToken.None);
        await Assert.That(explorer.Modded).IsTrue();
        var orphan = explorer.Visible.ShouldHaveSingleItem();
        await Assert.That(orphan.IsMissing).IsTrue();
        await Assert.That(orphan.Backups.Count).IsEqualTo(5);
        foreach (var b in orphan.Backups) Path.GetExtension(b.FilePath).ShouldNotBe(".wld");
        await Assert.That(orphan.Backups).HasSingleItem(b => b.IsAutosave);
        explorer.ToggleFavorite(orphan);
        await Assert.That(File.Exists(Favorites)).IsFalse();
        File.WriteAllBytes(Path.Combine(Worlds, "orphan.wld.bak"), [2]);
        await explorer.RefreshAsync(CancellationToken.None);
        explorer.Modded = false;
        await Assert.That(explorer.Visible.ShouldHaveSingleItem().Backups).HasSingleItem();
    }

    [Test]
    public async Task ManualBackupsAreNewCopiesAndDeletionRequiresAnUnchangedListedBackup()
    {
        var file = Path.Combine(Worlds, "sample.wld");
        File.WriteAllBytes(file, [7, 8]);
        var explorer = Explore(Worlds);
        await explorer.RefreshAsync(CancellationToken.None);
        var entry = explorer.Visible.ShouldHaveSingleItem();
        await explorer.CreateBackupAsync(entry);
        await Assert.That(explorer.SelectedWorld).IsSameReferenceAs(entry);
        await Assert.That(entry.Backups.Count).IsEqualTo(2);
        foreach (var backup in entry.Backups) await Assert.That(File.ReadAllBytes(backup.FilePath).AsSpan().SequenceEqual(File.ReadAllBytes(file))).IsTrue();
        explorer.DeleteConfirmedBackup(new TEdit.ViewModel.BackupEntryViewModel(file));
        await Assert.That(File.Exists(file)).IsTrue();
        var bak = entry.Backups.Single(b => b.IsTerrariaBackup);
        File.WriteAllBytes(bak.FilePath, [1]);
        await explorer.CreateBackupAsync(entry);
        explorer.DeleteConfirmedBackup(bak);
        await Assert.That(File.ReadAllBytes(bak.FilePath)).IsEquivalentTo(new byte[] { 1 }, CollectionOrdering.Matching);
        explorer.DeleteConfirmedBackup(entry.Backups.Single(b => b.IsTEditBackup));
        await Assert.That(entry.Backups.ShouldHaveSingleItem()).IsSameReferenceAs(bak);
        await Assert.That(File.Exists(file + ".TEdit")).IsFalse();
        await Assert.That(File.Exists(file)).IsTrue();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ClearButtonShowsTheExactScopeAndOnlyDeletesAfterConfirmation(bool confirm)
    {
        string file = Fixture(Autosaves, "queued.autosave");
        var explorer = Explore(Worlds);
        var dialog = new WorldExplorerDialog(explorer) { Width = 680, Height = 370 };
        async Task WaitUntil(Func<bool> condition)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (!condition()) await Task.Delay(10, timeout.Token);
        }
        try
        {
            dialog.Show();
            await WaitUntil(() => !explorer.IsLoading && explorer.HasCache);
            var clear = dialog.FindControl<Button>("ClearCacheButton")!;
            await Assert.That(clear.IsEffectivelyEnabled).IsTrue();
            clear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => dialog.OwnedWindows.Any());
            var prompt = dialog.OwnedWindows.ShouldHaveSingleItem();
            await Assert.That(prompt.Title).IsEqualTo(Language.dialog_clear_cache_title);
            var expected = string.Format(Language.ResourceManager.GetString("dialog_clear_desktop_cache_prompt", Language.Culture)!,
                1, FilePathUtility.FormatFileSize(3));
            await Assert.That(prompt.GetVisualDescendants().OfType<TextBlock>()).Contains(text => text.Text == expected);
            await Assert.That(File.Exists(file)).IsTrue();
            var action = confirm ? Language.dialog_clear_cache_button : Language.common_cancel;
            prompt.GetVisualDescendants().OfType<Button>().Single(b => Equals(action, b.Content))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => !explorer.IsLoading);
            await Assert.That(File.Exists(file)).IsEqualTo(!confirm);
            await Assert.That(explorer.HasCache).IsEqualTo(!confirm);
            if (confirm)
            {
                await WaitUntil(() => dialog.OwnedWindows.Any());
                var result = dialog.OwnedWindows.ShouldHaveSingleItem();
                await Assert.That(result.Title).IsEqualTo(Language.dialog_cache_cleared_title);
                result.Close();
            }
            else await Assert.That(dialog.OwnedWindows).IsEmpty();
        }
        finally { dialog.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments(680, 370)]
    [Arguments(970, 630)]
    public async Task WorldAndBackupPreviewRemainReachableAndCloseWithoutOpeningADocument(int width, int height)
    {
        var model = new NewWorldViewModel();
        var draft = model.Draft;
        draft.Title = "Preview";
        draft.TilesWide = 900;
        draft.TilesHigh = 450;
        draft.GroundLevel = 100;
        draft.RockLevel = 190;
        draft.GenerateCaves = draft.GenerateUnderworld = false;
        draft.HillSize = 0;
        var world = await model.CreateAsync(null, default);
        string path = Path.Combine(Worlds, "preview.wld");
        await World.SaveAsync(world, path);
        string backup = Path.Combine(Autosaves, "preview.autosave");
        File.Copy(path, backup);
        var explorer = Explore(Worlds);
        var dialog = new WorldExplorerDialog(explorer) { Width = width, Height = height };
        var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        explorer.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(explorer.IsLoading) && !explorer.IsLoading) loaded.TrySetResult();
        };
        void CheckBounds(Control control)
        {
            control.IsEffectivelyVisible.ShouldBeTrue();
            (control.Bounds.Width > 0 && control.Bounds.Height > 0).ShouldBeTrue();
            var origin = control.TranslatePoint(default, dialog)!.Value;
            var corner = control.TranslatePoint(new Point(control.Bounds.Width, control.Bounds.Height), dialog)!.Value;
            origin.X.ShouldBeInRange(0, width);
            origin.Y.ShouldBeInRange(0, height);
            corner.X.ShouldBeInRange(0, width);
            corner.Y.ShouldBeInRange(0, height);
        }
        try
        {
            dialog.Show();
            await loaded.Task;
            dialog.FindControl<ListBox>("WorldList")!.SelectedIndex = 0;
            var clear = dialog.FindControl<Button>("ClearCacheButton")!;
            var close = dialog.FindControl<Button>("ClosePreviewButton")!;
            var map = dialog.FindControl<SkiaMinimapRenderBox>("PreviewMap")!;
            foreach (var (key, expected) in new[]
            {
                (Language.world_explorer_preview_tooltip, path),
                (Language.world_explorer_preview_backup_tooltip, backup)
            })
            {
                Dispatcher.UIThread.RunJobs();
                dialog.UpdateLayout();
                var preview = dialog.GetVisualDescendants().OfType<Button>().Where(b => Equals(ToolTip.GetTip(b), key)).ShouldHaveSingleItem();
                CheckBounds(preview);
                CheckBounds(clear);
                await Assert.That(clear.IsEnabled).IsTrue();
                var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                explorer.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(explorer.IsPreviewLoading) && !explorer.IsPreviewLoading) ready.TrySetResult();
                };
                preview.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
                Dispatcher.UIThread.RunJobs();
                dialog.UpdateLayout();
                await Assert.That(explorer.PreviewTitle).IsEqualTo(string.Format(Language.world_explorer_preview_format, Path.GetFileName(expected)));
                await Assert.That(map.World?.Title).IsEqualTo("Preview");
                await Assert.That(dialog.FindControl<TextBlock>("Message")!.Text).IsEqualTo(expected);
                CheckBounds(map);
                CheckBounds(close);
                CheckBounds(clear);
                close.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Assert.That(explorer.ShowPreviewPanel).IsFalse();
                await Assert.That(explorer.PreviewWorld).IsNull();
            }
        }
        finally { dialog.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments("new")]
    [Arguments("cancel")]
    [Arguments("world")]
    [Arguments("backup")]
    public async Task DialogReturnsRequestedActionOrExactPath(string choice)
    {
        string world = Path.Combine(Worlds, "local.wld");
        string backup = world + ".TEdit.2";
        File.WriteAllBytes(world, [1]);
        File.WriteAllBytes(backup, [2]);
        var owner = new Window();
        owner.Show();
        try
        {
            var explorer = Explore(Worlds);
            var dialog = new WorldExplorerDialog(explorer);
            var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            explorer.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(explorer.IsLoading) && !explorer.IsLoading) loaded.TrySetResult();
            };
            var result = dialog.ShowDialog<string?>(owner);
            await loaded.Task;
            Dispatcher.UIThread.RunJobs();
            var modes = dialog.GetVisualDescendants().OfType<RadioButton>().ToArray();
            modes.Single(b => Equals(b.Content, Language.world_explorer_tab_tmodloader)).IsChecked = true;
            await Assert.That(explorer.IsEmpty).IsTrue();
            modes.Single(b => Equals(b.Content, Language.world_explorer_tab_vanilla)).IsChecked = true;
            await Assert.That(explorer.IsEmpty).IsFalse();
            var list = dialog.FindControl<ListBox>("WorldList")!;
            var backups = dialog.FindControl<ListBox>("BackupList")!;
            var button = dialog.FindControl<Button>("OpenButton")!;
            await Assert.That(button.IsEnabled).IsFalse();
            if (choice is "backup" or "world")
            {
                list.SelectedIndex = 0;
                await Assert.That(backups.Items).HasSingleItem();
                if (choice == "backup") backups.SelectedIndex = 0;
            }
            else
            {
                string label = choice == "new" ? Language.menu_file_new : Language.common_cancel;
                button = dialog.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, label));
            }
            await Assert.That(button.IsEnabled).IsTrue();
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Assert.That(await result).IsEqualTo(choice switch { "new" => "", "world" => world, "backup" => backup, _ => null });
        }
        finally
        {
            owner.Close();
        }
    }

    [Test]
    [Arguments("windows", false, @"%USERPROFILE%\Documents\My Games\Terraria\Worlds")]
    [Arguments("windows", true, @"%USERPROFILE%\Documents\My Games\Terraria\tModLoader\Worlds")]
    [Arguments("mac", false, "~/Library/Application Support/Terraria/Worlds")]
    [Arguments("mac", true, "~/Library/Application Support/Terraria/tModLoader/Worlds")]
    [Arguments("linux", false, "~/.local/share/Terraria/Worlds")]
    [Arguments("linux", true, "~/.local/share/Terraria/tModLoader/Worlds")]
    [Arguments("", false, null)]
    [Arguments(null, true, null)]
    public async Task APageNamesTheGameFolderOfItsDesktopSystemOnly(string? system, bool modded, string? expected) =>
        await Assert.That(WorldExplorerViewModel.GameFolderFor(system, modded)).IsEqualTo(expected);
}
