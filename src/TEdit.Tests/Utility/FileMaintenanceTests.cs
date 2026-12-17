using System;
using System.Collections.Generic;
using System.IO;
using Shouldly;
using TEdit.Utility;

namespace TEdit.Tests.Utility;

public sealed class FileMaintenanceTests : IDisposable
{
    private readonly string _tempDirectory =
        Path.Combine(Path.GetTempPath(), "TEditFileMaintenanceTests", Guid.NewGuid().ToString("N"));

    public FileMaintenanceTests() => Directory.CreateDirectory(_tempDirectory);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_tempDirectory, true);
        }
        catch
        {
        }
    }

    [Test]
    public void ClearDirectoryContents_DeletesNestedFilesAndPreservesExclusions()
    {
        string nestedDirectory = Path.Combine(_tempDirectory, "nested");
        Directory.CreateDirectory(nestedDirectory);
        string firstFile = Path.Combine(_tempDirectory, "first.cache");
        string secondFile = Path.Combine(nestedDirectory, "second.cache");
        string excludedFile = Path.Combine(_tempDirectory, "alive.txt");
        File.WriteAllText(firstFile, "1234");
        File.WriteAllText(secondFile, "56789");
        File.WriteAllText(excludedFile, "keep");

        var result = FileMaintenance.ClearDirectoryContents(
            _tempDirectory,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { excludedFile });

        result.DeletedFileCount.ShouldBe(2);
        result.FreedBytes.ShouldBe(9);
        result.FailedFileCount.ShouldBe(0);
        File.Exists(firstFile).ShouldBeFalse();
        File.Exists(secondFile).ShouldBeFalse();
        File.Exists(excludedFile).ShouldBeTrue();
        Directory.Exists(nestedDirectory).ShouldBeFalse();
    }

    private string Write(string name, string text)
    {
        string path = Path.Combine(_tempDirectory, name);
        File.WriteAllText(path, text);
        return path;
    }

    private string? Text(string name)
    {
        string path = Path.Combine(_tempDirectory, name);
        return File.Exists(path) ? File.ReadAllText(path) : null;
    }

    [Test]
    public void BackupBeforeSave_RotatesWorldAndSidecarTogether()
    {
        string world = Write("a.wld", "world 1");
        string sidecar = Write("a.twld", "mods 1");
        FileMaintenance.BackupBeforeSave(world, 2);
        File.WriteAllText(world, "world 2");
        File.Delete(sidecar);
        FileMaintenance.BackupBeforeSave(world, 2);
        Text("a.wld.TEdit").ShouldBe("world 2");
        Text("a.twld.TEdit").ShouldBeNull();
        Text("a.wld.TEdit.2").ShouldBe("world 1");
        Text("a.twld.TEdit.2").ShouldBe("mods 1");

        File.WriteAllText(sidecar, "mods 3");
        FileMaintenance.BackupBeforeSave(world, 2);
        Text("a.twld.TEdit").ShouldBe("mods 3");
        Text("a.twld.TEdit.2").ShouldBeNull();
        Text("a.wld.TEdit.3").ShouldBeNull();
    }

    [Test]
    public void BackupBeforeSave_LeavesTheDesktopSidecarOutOfAPhoneBackup()
    {
        string world = Write("a.world", "phone");
        Write("a.twld", "mods");
        FileMaintenance.BackupBeforeSave(world, 2);
        Text("a.world.TEdit").ShouldBe("phone");
        Text("a.twld.TEdit").ShouldBeNull();
    }

    [Test]
    public void MigrateLegacyTEditBackups_NeverTurnsASidecarIntoAWorld()
    {
        // Both files usually have the same time, and the sidecar sorts first.
        var time = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(Write("a.twld.TEdit", "mods"), time);
        File.SetLastWriteTimeUtc(Write("a.wld.TEdit", "world"), time);
        Write("orphan.twld.TEdit", "mods");
        FileMaintenance.MigrateLegacyTEditBackups(_tempDirectory, Path.Combine(_tempDirectory, "backups"));
        Text("backups/a.20260102030405.wld").ShouldBe("world");
        Text("backups/a.20260102030405.twld").ShouldBe("mods");
        Directory.GetFiles(Path.Combine(_tempDirectory, "backups")).Length.ShouldBe(2);

        FileMaintenance.CleanupOldWorldBackups("a", Path.Combine(_tempDirectory, "backups"), 0);
        Directory.GetFiles(Path.Combine(_tempDirectory, "backups")).ShouldBeEmpty();
    }
}
