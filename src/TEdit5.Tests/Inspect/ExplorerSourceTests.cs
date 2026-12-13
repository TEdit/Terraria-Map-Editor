using System.Text.Json;
using TEdit5.Services;
using TEdit5.ViewModels.Inspect;

namespace TEdit5.Tests.Inspect;

public sealed class ExplorerSourceTests
{
    [Test]
    public async Task CloudAndRecentSourcesAreDistinctSearchableAndNonRecursive()
    {
        using var temp = new TempFolder();
        string Folder(string name) => temp.Root.CreateSubdirectory(name).FullName;
        string Fixture(string directory, string name)
        {
            string path = Path.Combine(directory, name);
            File.WriteAllBytes(path, [1, 2, 3]);
            return path;
        }
        var local = Folder("Worlds");
        var external = Folder("Elsewhere");
        var explicitRoot = Folder("Custom");
        var discovered = Folder("Steam");
        var settings = new EditorPreferences { SteamWorldsPath = explicitRoot };
        var localFile = Fixture(local, "same.wld");
        var cloud = Fixture(explicitRoot, "same.wld");
        var other = Fixture(discovered, "same.wld");
        var recent = Fixture(external, "recent.wld");
        Fixture(external, "unrelated.wld");
        var missing = Path.Combine(external, "gone.world");
        foreach (var path in new[] { localFile, cloud, recent, recent, missing }) settings.RememberWorld(path);
        var cache = new WorldCache(Folder("Backups"), Folder("Autosaves"));
        var explorer = new WorldExplorerViewModel(local, Path.Combine(temp.Root.FullName, "favorites.json"), cache,
            settings, () => [("one", explicitRoot), ("two", discovered), ("three", local)]);
        await explorer.RefreshAsync(default);
        await Assert.That(explorer.Error).IsNull();
        await Assert.That(explorer.Visible.Length).IsEqualTo(5);
        await Assert.That(explorer.Visible.Single(w => w.FilePath == missing).IsMissing).IsTrue();
        await Assert.That(explorer.Visible.Single(w => w.FilePath == recent).IsRecent).IsTrue();
        await Assert.That(explorer.Visible.Single(w => w.FilePath == localFile).IsCloudSave).IsFalse();
        await Assert.That(explorer.Visible.Single(w => w.FilePath == cloud).CloudUserId).IsNull();
        explorer.Search = "two";
        await Assert.That(explorer.Visible.ShouldHaveSingleItem().FilePath).IsEqualTo(other);
        var unavailable = new WorldExplorerViewModel(local, Path.Combine(temp.Root.FullName, "favorites.json"), cache,
            settings, () => throw new UnauthorizedAccessException());
        await unavailable.RefreshAsync(default);
        await Assert.That(unavailable.Error).IsNull();
        await Assert.That(unavailable.Visible.Length).IsEqualTo(4);
    }

    [Test]
    public async Task RecentsRoundTripWithoutDuplicatesBackupsOrAutosaves()
    {
        var settings = new EditorPreferences();
        string World(int number) => Path.Combine(Path.GetTempPath(), number + ".wld");
        for (int i = 0; i <= 20; i++) settings.RememberWorld(World(i));
        settings.RememberWorld(World(5));
        settings.RememberWorld(World(6) + ".bak");
        settings.RememberWorld(World(7) + ".TEdit.3");
        settings.RememberWorld(Path.Combine(DocumentService.BackupDirectory, "world.wld"));
        settings.RememberWorld(Path.Combine(DocumentService.AutosaveDirectory, "world.autosave"));
        var restored = JsonSerializer.Deserialize<EditorPreferences>(JsonSerializer.Serialize(settings))!;
        await Assert.That(restored.RecentWorlds.Count).IsEqualTo(20);
        await Assert.That(restored.RecentWorlds[0]).IsEqualTo(World(5));
        await Assert.That(restored.RecentWorlds[1]).IsEqualTo(World(20));
        await Assert.That(restored.RecentWorlds).DoesNotContain(World(0));
    }

    private sealed class TempFolder : IDisposable
    {
        public DirectoryInfo Root { get; } = Resolve(Directory.CreateTempSubdirectory("TEdit5-sources-"));
        private static DirectoryInfo Resolve(DirectoryInfo folder)
        {
            if (folder.Parent == null) return folder;
            var current = new DirectoryInfo(Path.Combine(Resolve(folder.Parent).FullName, folder.Name));
            return current.ResolveLinkTarget(true) as DirectoryInfo ?? current;
        }
        public void Dispose() => Root.Delete(true);
    }
}
