using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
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
    // Give ordinary fixtures a physical path so the explorer's ancestor checks still apply.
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

    [Fact]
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
        Assert.Null(explorer.Error);
        Assert.True(explorer.HasCache);
        Assert.Equal(2, explorer.Visible.Length);
        var local = explorer.Visible.Single(w => !w.IsMissing);
        Assert.Equal(phone, local.FilePath);
        Assert.Equal(3, local.Backups.Count);
        Assert.Contains(local.Backups, b => b.FilePath == cached);
        Assert.Contains(local.Backups, b => b.FilePath == autosave && b.IsAutosave);
        var orphan = explorer.Visible.Single(w => w.IsMissing);
        Assert.Equal(missing, Assert.Single(orphan.Backups).FilePath);
        explorer.Modded = true;
        var modded = Assert.Single(explorer.Visible);
        var backup = Assert.Single(modded.Backups);
        Assert.Equal(manual, backup.FilePath);
        Assert.Contains(DocumentService.SidecarPath(manual), explorer.BackupPrompt(backup));
        explorer.SelectedWorld = modded;
        explorer.DeleteConfirmedBackup(backup);
        Assert.False(File.Exists(manual));
        Assert.False(File.Exists(DocumentService.SidecarPath(manual)));
        Assert.True(File.Exists(cached));
        Assert.True(File.Exists(Path.Combine(Mods, "a.b.twld")));
    }

    [Fact]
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
        Assert.Null(await explorer.ClearCacheAsync(message => { prompt = message; return Task.FromResult(false); }, default));
        var expected = string.Format(Language.ResourceManager.GetString("dialog_clear_desktop_cache_prompt", Language.Culture)!,
            generated.Length, FilePathUtility.FormatFileSize(15));
        Assert.Equal(expected, prompt);
        Assert.All(generated, p => Assert.True(File.Exists(p)));
        Assert.Null(await explorer.ClearCacheAsync(_ => Task.FromResult(true), new CancellationToken(true)));
        Assert.All(generated, p => Assert.True(File.Exists(p)));
        var result = await explorer.ClearCacheAsync(_ => Task.FromResult(true), default);
        Assert.Equal(string.Format(Language.dialog_cache_cleared_result, generated.Length, FilePathUtility.FormatFileSize(15)), result);
        Assert.All(generated, p => Assert.False(File.Exists(p)));
        Assert.All(kept, p => Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(p)));
        Assert.Equal(favorites, File.ReadAllBytes(Favorites));
        Assert.False(explorer.HasCache);
        Assert.False(explorer.IsLoading);
    }

    [Fact]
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
        Assert.Contains(string.Format(Language.dialog_cache_cleared_failed, 2), result);
        Assert.True(File.Exists(autosave));
        Assert.True(File.Exists(sidecar));
        Assert.True(File.Exists(Path.Combine(Autosaves, "added.autosave")));
        Assert.True(explorer.HasCache);
    }

    [Fact]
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
            Assert.Skip("The test user cannot create symbolic links.");
        }
        var directory = Directory.CreateDirectory(Path.Combine(Worlds, "folder"));
        var nested = Fixture(directory.FullName, "nested.autosave");
        var alias = new DirectoryInfo(Path.Combine(linkedFolder, "folder"));
        Assert.Empty(new WorldCache(Backups, alias.FullName).Scan(default));
        var physical = PhysicalDirectory(alias);
        var entry = Assert.Single(new WorldCache(Backups, physical.FullName).Scan(default));
        Assert.Equal(nested, entry.World.Path, ignoreCase: OperatingSystem.IsWindows());
        var explorer = Explore(Worlds);
        await explorer.RefreshAsync(default);
        Assert.False(explorer.HasCache);
        Assert.Null(await explorer.ClearCacheAsync(_ => throw new Xunit.Sdk.XunitException("Empty cache prompted"), default));
        Assert.True(File.Exists(real));
        Assert.True(File.Exists(nested));
        Assert.NotNull(new FileInfo(link).LinkTarget);
    }

    [Fact]
    public async Task ManualBackupPreservesPairedModDataAndDeletesOnlyTheConfirmedGeneration()
    {
        var file = Fixture(Mods, "mod.wld");
        var sidecar = Fixture(Mods, "mod.twld");
        File.AppendAllText(sidecar, "sidecar");
        var explorer = Explore(Mods);
        await explorer.RefreshAsync(default);
        var world = Assert.Single(explorer.Visible);
        await explorer.CreateBackupAsync(world);
        Assert.Null(explorer.Error);
        Assert.Equal(2, world.Backups.Count);
        foreach (var backup in world.Backups)
        {
            Assert.Equal(File.ReadAllBytes(sidecar), File.ReadAllBytes(DocumentService.SidecarPath(backup.FilePath)));
            Assert.Contains(DocumentService.SidecarPath(backup.FilePath), explorer.BackupPrompt(backup));
        }
        explorer.DeleteConfirmedBackup(world.Backups.Single(b => b.IsTEditBackup));
        Assert.False(File.Exists(sidecar + ".TEdit"));
        Assert.True(File.Exists(sidecar + ".bak"));
        Assert.True(File.Exists(file));
        Assert.True(File.Exists(sidecar));
    }

    [Fact]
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
        Assert.Null(explorer.Error);
        Assert.Equal(2, explorer.Visible.Length);
        Assert.Single(explorer.Visible, w => w.IsCorrupt);
        explorer.Search = "ExploRer teSt";
        var entry = Assert.Single(explorer.Visible);
        Assert.Equal("Explorer test", entry.Title);
        Assert.False(entry.IsCorrupt);
        Assert.Equal((200, 450), (entry.TilesWide, entry.TilesHigh));
        Assert.Equal(world.Version, entry.Version);
        Assert.Equal(modified, entry.LastModified);
        Assert.Equal(original.LongLength, entry.FileSizeBytes);
        Assert.False(entry.IsFavorite);
        explorer.ToggleFavorite(entry);
        Assert.True(entry.IsFavorite);
        Assert.True(File.Exists(Favorites));
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Equal(modified, File.GetLastWriteTimeUtc(path));

        explorer = Explore(Mods);
        await explorer.RefreshAsync(CancellationToken.None);
        Assert.True(explorer.Modded);
        Assert.Equal(2, explorer.Visible.Length);
        explorer.Search = "test-SAVE";
        Assert.False(Assert.Single(explorer.Visible).IsFavorite);
        explorer.Modded = false;
        explorer.Search = "";
        Assert.True(explorer.Visible[0].IsFavorite);
        Assert.Equal(path, explorer.Visible[0].FilePath);
    }

    [Fact]
    public async Task AssociatesOnlyWorldBackupsFromTheSameFolderAndSurvivesCancellation()
    {
        var file = Path.Combine(Mods, "orphan.wld");
        foreach (string suffix in new[] { ".bak", ".bak2", ".TEdit", ".TEdit.2", ".autosave", ".tmp", ".TEditSch", ".TEdit.abc" })
            File.WriteAllBytes(file + suffix, [1]);
        var explorer = Explore(Worlds);
        await explorer.RefreshAsync(new CancellationToken(canceled: true));
        Assert.False(explorer.IsLoading);
        Assert.True(explorer.IsEmpty);
        await explorer.RefreshAsync(CancellationToken.None);
        Assert.True(explorer.Modded);
        var orphan = Assert.Single(explorer.Visible);
        Assert.True(orphan.IsMissing);
        Assert.Equal(5, orphan.Backups.Count);
        Assert.All(orphan.Backups, b => Assert.NotEqual(".wld", Path.GetExtension(b.FilePath)));
        Assert.Single(orphan.Backups, b => b.IsAutosave);
        explorer.ToggleFavorite(orphan);
        Assert.False(File.Exists(Favorites));
        File.WriteAllBytes(Path.Combine(Worlds, "orphan.wld.bak"), [2]);
        await explorer.RefreshAsync(CancellationToken.None);
        explorer.Modded = false;
        Assert.Single(Assert.Single(explorer.Visible).Backups);
    }

    [Fact]
    public async Task ManualBackupsAreNewCopiesAndDeletionRequiresAnUnchangedListedBackup()
    {
        var file = Path.Combine(Worlds, "sample.wld");
        File.WriteAllBytes(file, [7, 8]);
        var explorer = Explore(Worlds);
        await explorer.RefreshAsync(CancellationToken.None);
        var entry = Assert.Single(explorer.Visible);
        await explorer.CreateBackupAsync(entry);
        Assert.Same(entry, explorer.SelectedWorld);
        Assert.Equal(2, entry.Backups.Count);
        foreach (var backup in entry.Backups) Assert.Equal(File.ReadAllBytes(file), File.ReadAllBytes(backup.FilePath));
        explorer.DeleteConfirmedBackup(new TEdit.ViewModel.BackupEntryViewModel(file));
        Assert.True(File.Exists(file));
        var bak = entry.Backups.Single(b => b.IsTerrariaBackup);
        File.WriteAllBytes(bak.FilePath, [1]);
        await explorer.CreateBackupAsync(entry);
        explorer.DeleteConfirmedBackup(bak);
        Assert.Equal(new byte[] { 1 }, File.ReadAllBytes(bak.FilePath));
        explorer.DeleteConfirmedBackup(entry.Backups.Single(b => b.IsTEditBackup));
        Assert.Same(bak, Assert.Single(entry.Backups));
        Assert.False(File.Exists(file + ".TEdit"));
        Assert.True(File.Exists(file));
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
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
            Assert.True(clear.IsEffectivelyEnabled);
            clear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => dialog.OwnedWindows.Any());
            var prompt = Assert.Single(dialog.OwnedWindows);
            Assert.Equal(Language.dialog_clear_cache_title, prompt.Title);
            var expected = string.Format(Language.ResourceManager.GetString("dialog_clear_desktop_cache_prompt", Language.Culture)!,
                1, FilePathUtility.FormatFileSize(3));
            Assert.Contains(prompt.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == expected);
            Assert.True(File.Exists(file));
            var action = confirm ? Language.dialog_clear_cache_button : Language.common_cancel;
            prompt.GetVisualDescendants().OfType<Button>().Single(b => Equals(action, b.Content))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitUntil(() => !explorer.IsLoading);
            Assert.Equal(!confirm, File.Exists(file));
            Assert.Equal(!confirm, explorer.HasCache);
            if (confirm)
            {
                await WaitUntil(() => dialog.OwnedWindows.Any());
                var result = Assert.Single(dialog.OwnedWindows);
                Assert.Equal(Language.dialog_cache_cleared_title, result.Title);
                result.Close();
            }
            else Assert.Empty(dialog.OwnedWindows);
        }
        finally { dialog.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(680, 370)]
    [InlineData(970, 630)]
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
            Assert.True(control.IsEffectivelyVisible);
            Assert.True(control.Bounds.Width > 0 && control.Bounds.Height > 0);
            var origin = control.TranslatePoint(default, dialog)!.Value;
            var corner = control.TranslatePoint(new Point(control.Bounds.Width, control.Bounds.Height), dialog)!.Value;
            Assert.InRange(origin.X, 0, width);
            Assert.InRange(origin.Y, 0, height);
            Assert.InRange(corner.X, 0, width);
            Assert.InRange(corner.Y, 0, height);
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
                var preview = Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), b => Equals(ToolTip.GetTip(b), key));
                CheckBounds(preview);
                CheckBounds(clear);
                Assert.True(clear.IsEnabled);
                var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                explorer.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(explorer.IsPreviewLoading) && !explorer.IsPreviewLoading) ready.TrySetResult();
                };
                preview.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
                Dispatcher.UIThread.RunJobs();
                dialog.UpdateLayout();
                Assert.Equal(string.Format(Language.world_explorer_preview_format, Path.GetFileName(expected)), explorer.PreviewTitle);
                Assert.Equal("Preview", map.World?.Title);
                Assert.Equal(expected, dialog.FindControl<TextBlock>("Message")!.Text);
                CheckBounds(map);
                CheckBounds(close);
                CheckBounds(clear);
                close.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.False(explorer.ShowPreviewPanel);
                Assert.Null(explorer.PreviewWorld);
            }
        }
        finally { dialog.Close(); }
    }

    [AvaloniaTheory]
    [InlineData("new")]
    [InlineData("cancel")]
    [InlineData("world")]
    [InlineData("backup")]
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
            Assert.True(explorer.IsEmpty);
            modes.Single(b => Equals(b.Content, Language.world_explorer_tab_vanilla)).IsChecked = true;
            Assert.False(explorer.IsEmpty);
            var list = dialog.FindControl<ListBox>("WorldList")!;
            var backups = dialog.FindControl<ListBox>("BackupList")!;
            var button = dialog.FindControl<Button>("OpenButton")!;
            Assert.False(button.IsEnabled);
            if (choice is "backup" or "world")
            {
                list.SelectedIndex = 0;
                Assert.Single(backups.Items);
                if (choice == "backup") backups.SelectedIndex = 0;
            }
            else
            {
                string label = choice == "new" ? Language.menu_file_new : Language.common_cancel;
                button = dialog.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, label));
            }
            Assert.True(button.IsEnabled);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(choice switch { "new" => "", "world" => world, "backup" => backup, _ => null }, await result);
        }
        finally
        {
            owner.Close();
        }
    }
}
