using System.ComponentModel;
using System.IO;
using Shouldly;
using TEdit.Render;
using TEdit.Scripting.Api;
using TEdit.Terraria;
using TEdit.Terraria.IO;
using TEdit.Terraria.TModLoader;
using TEdit.Tests.Scripting;
using TEdit.ViewModel;

namespace TEdit.Tests.ViewModel;

/// <summary>Saves must not replace files that another program changed, or change the format unasked.</summary>
[NotInParallel]
public sealed class WorldSaveSafetyTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("tedit-unattended-");
    private string WorldPath => Path.Combine(_folder.FullName, "world.wld");
    private string SidecarPath => Path.Combine(_folder.FullName, "world.twld");

    public void Dispose() => _folder.Delete(recursive: true);

    [Test]
    public Task AutosaveDoesNotHideAnExternalChange() => Run(async vm =>
    {
        // Older and newer copies are both external changes.
        foreach (int hours in new[] { 1, -1 })
        {
            File.SetLastWriteTimeUtc(WorldPath, File.GetLastWriteTimeUtc(WorldPath).AddHours(hours));
            var external = File.ReadAllBytes(WorldPath);
            (await vm.AutosaveAsync()).ShouldBeTrue();
            (await vm.SaveUnattendedAsync()).ShouldBe("file_changed");
            File.ReadAllBytes(WorldPath).ShouldBe(external);
            WorldFileState.Read(WorldPath).Track(vm.CurrentWorld);
        }
        (await vm.SaveUnattendedAsync()).ShouldBeNull();
        (await vm.SaveUnattendedAsync()).ShouldBeNull();
    });

    [Test]
    public Task AChangedSidecarStopsTheSave() => Run(async vm =>
    {
        var world = File.ReadAllBytes(WorldPath);
        byte[] external = [1, 2, 3];
        File.WriteAllBytes(SidecarPath, external);
        (await vm.SaveUnattendedAsync()).ShouldBe("file_changed");
        File.ReadAllBytes(SidecarPath).ShouldBe(external);
        File.ReadAllBytes(WorldPath).ShouldBe(world);
    }, modded: true);

    [Test]
    public Task TheBackupHoldsBothFiles() => Run(async vm =>
    {
        var world = File.ReadAllBytes(WorldPath);
        var sidecar = File.ReadAllBytes(SidecarPath);
        vm.CurrentWorld.Title = "Changed";
        vm.CurrentWorld.TwldData.RawTag.Set("generation", "changed");
        (await vm.SaveUnattendedAsync()).ShouldBeNull();
        File.ReadAllBytes(WorldPath + ".TEdit").ShouldBe(world);
        File.ReadAllBytes(SidecarPath + ".TEdit").ShouldBe(sidecar);
        File.ReadAllBytes(SidecarPath).ShouldNotBe(sidecar);
    }, modded: true);

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public Task AChangeWhileSavingIsKept(bool changeSidecar) => Run(async vm =>
    {
        string changed = changeSidecar ? SidecarPath : WorldPath;
        string other = changeSidecar ? WorldPath : SidecarPath;
        var untouched = File.ReadAllBytes(other);
        byte[] external = [1, 2, 3];
        // The writer raises the revision after the first checks, while it fills the temporary file.
        void Change(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(World.FileRevision)) File.WriteAllBytes(changed, external);
        }
        uint revision = vm.CurrentWorld.FileRevision;
        vm.CurrentWorld.PropertyChanged += Change;
        try { (await vm.SaveUnattendedAsync()).ShouldBe("file_changed"); }
        finally { vm.CurrentWorld.PropertyChanged -= Change; }
        File.ReadAllBytes(changed).ShouldBe(external);
        File.ReadAllBytes(other).ShouldBe(untouched);
        vm.CurrentWorld.FileRevision.ShouldBe(revision);
        Directory.GetFileSystemEntries(_folder.FullName).Length.ShouldBe(2);
    }, modded: true);

    [Test]
    [Arguments("world.twld")]
    [Arguments("world.wld")]
    [Arguments("world.twld.TEdit")]
    public Task ALockedFileNeverLeavesHalfASave(string locked) => Run(async vm =>
    {
        (await vm.SaveUnattendedAsync()).ShouldBeNull();
        var before = Contents();
        before.Count.ShouldBe(4);
        uint revision = vm.CurrentWorld.FileRevision;
        vm.CurrentWorld.Title = "Changed";
        vm.CurrentWorld.TwldData.RawTag.Set("generation", "changed");
        // Other programs may still read the file, but not replace it.
        using (File.Open(Path.Combine(_folder.FullName, locked), FileMode.Open, FileAccess.Read, FileShare.Read))
            (await vm.SaveUnattendedAsync()).ShouldBe("save_failed");
        var after = Contents();
        after["world.wld"].ShouldBe(before["world.wld"]);
        after["world.twld"].ShouldBe(before["world.twld"]);
        // Older backups may have moved up, but only as pairs. Nothing temporary is left.
        after.Keys.ShouldAllBe(name => name.StartsWith("world."));
        after.Keys.Where(name => name.StartsWith("world.wld")).Select(name => name.Replace(".wld", ".twld"))
            .ShouldBe(after.Keys.Where(name => name.StartsWith("world.twld")), ignoreOrder: true);
        vm.CurrentWorld.FileRevision.ShouldBe(revision);
        vm.HasUnsavedUserChanges.ShouldBeTrue();
        (await vm.SaveUnattendedAsync()).ShouldBeNull();

        Dictionary<string, string> Contents() => Directory.GetFileSystemEntries(_folder.FullName)
            .ToDictionary(path => Path.GetFileName(path), path => Convert.ToHexString(File.ReadAllBytes(path)));
    }, modded: true);

    [Test]
    public Task AWorldFromElsewhereIsNotSavedOverTheOpenFile() => Run(async vm =>
    {
        // As when a replay replaces the open world.
        var bytes = File.ReadAllBytes(WorldPath);
        var other = ExecutionWorldFixture.Create();
        other.LastSave = DateTime.UtcNow.AddHours(1);
        vm.CurrentWorld = other;
        (await vm.SaveUnattendedAsync()).ShouldBe("save_path_required");
        File.ReadAllBytes(WorldPath).ShouldBe(bytes);
    });

    [Test]
    public Task AFailedSaveAsKeepsTheCurrentFile() => Run(async vm =>
    {
        string blocked = Path.Combine(_folder.FullName, "blocked.wld");
        Directory.CreateDirectory(blocked);
        (await vm.SaveWorldFileAsync(279, unattended: true, saveAs: blocked)).ShouldBeFalse();
        vm.CurrentFile.ShouldBe(WorldPath);
        string other = Path.Combine(_folder.FullName, "other.wld");
        (await vm.SaveWorldFileAsync(279, saveAs: other)).ShouldBeTrue();
        vm.CurrentFile.ShouldBe(other);
        (await vm.SaveUnattendedAsync()).ShouldBeNull();
    });

    [Test]
    public Task APhoneExportKeepsAChangeMadeWhileConverting() => Run(async vm =>
    {
        string phone = Path.Combine(_folder.FullName, "phone.world");
        byte[] external = [1, 2, 3];
        var accepted = WorldFileState.Read(phone);
        File.WriteAllBytes(phone, external);
        await Should.ThrowAsync<WorldFileChangedException>(() =>
            WorldFiles.SaveAsync(vm.CurrentWorld, phone, 2, winPhone: true, accepted: accepted));
        File.ReadAllBytes(phone).ShouldBe(external);
        vm.CurrentWorld.IsWinPhone.ShouldBeFalse();
        (await vm.SaveWorldFileAsync(saveAsWinPhone: true, saveAs: Path.Combine(_folder.FullName, "new.world"))).ShouldBeTrue();
        vm.CurrentWorld.IsWinPhone.ShouldBeTrue();
    });

    [Test]
    public Task AnUnreadSidecarIsKept() => Run(async vm =>
    {
        // For example a damaged sidecar, after the user chose to open the world without it.
        byte[] unread = [1, 2, 3];
        File.WriteAllBytes(SidecarPath, unread);
        WorldFileState.Read(WorldPath).Track(vm.CurrentWorld);
        (await vm.SaveUnattendedAsync()).ShouldBeNull();
        File.ReadAllBytes(SidecarPath).ShouldBe(unread);
        File.ReadAllBytes(SidecarPath + ".TEdit").ShouldBe(unread);
    });

    [Test]
    public Task ABackupSidecarWithoutItsWorldDoesNotBlockSaving() => Run(async vm =>
    {
        (await vm.SaveUnattendedAsync()).ShouldBeNull();
        File.Delete(WorldPath + ".TEdit");
        File.Exists(SidecarPath + ".TEdit").ShouldBeTrue();
        var world = File.ReadAllBytes(WorldPath);
        var sidecar = File.ReadAllBytes(SidecarPath);
        vm.CurrentWorld.Title = "Changed";
        (await vm.SaveUnattendedAsync()).ShouldBeNull();
        File.ReadAllBytes(WorldPath + ".TEdit").ShouldBe(world);
        File.ReadAllBytes(SidecarPath + ".TEdit").ShouldBe(sidecar);
    }, modded: true);

    [Test]
    public Task APhoneBackupLeavesTheDesktopBackupSidecarAlone() => Run(async vm =>
    {
        // phone.world.TEdit and phone.wld.TEdit share the sidecar name phone.twld.TEdit.
        string phone = Path.Combine(_folder.FullName, "phone.world");
        string sidecar = Path.Combine(_folder.FullName, "phone.twld.TEdit");
        byte[] desktop = [1, 2, 3];
        File.Copy(Path.Combine(AppContext.BaseDirectory, "WorldFiles", "win-phone.world"), phone);
        File.Copy(phone, phone + ".TEdit");
        File.Copy(WorldPath, Path.Combine(_folder.FullName, "phone.wld.TEdit"));
        File.WriteAllBytes(sidecar, desktop);
        var state = WorldFileState.Read(phone);
        var (world, error) = World.LoadWorld(phone);
        error.ShouldBeNull();
        state.Track(world);
        foreach (int backups in new[] { 1, 3 })
        {
            await WorldFiles.SaveAsync(world, phone, backups);
            File.ReadAllBytes(sidecar).ShouldBe(desktop);
            Directory.GetFiles(_folder.FullName, "phone.twld*").ShouldBe([sidecar]);
        }
        File.Exists(phone + ".TEdit.2").ShouldBeTrue();
    });

    [Test]
    [Arguments("phone.wld")]
    [Arguments("phone.wld.TEdit")]
    public Task ASidecarIsNeverPutBesideAnotherWorld(string desktop) => Run(async vm =>
    {
        // The modded world phone.world would give the vanilla desktop world, or its backup, mod data.
        string phone = Path.Combine(_folder.FullName, "phone.world");
        File.Copy(WorldPath, phone);
        // Beside phone.wld the save itself would add the sidecar. For a backup, the backup would.
        if (desktop.EndsWith(".TEdit")) File.Copy(SidecarPath, Path.Combine(_folder.FullName, "phone.twld"));
        File.Copy(WorldPath, Path.Combine(_folder.FullName, desktop));
        var bytes = File.ReadAllBytes(phone);
        var sidecars = Directory.GetFiles(_folder.FullName, "phone.twld*");
        using (vm.BeginWorldOperation("Save"))
            await Should.ThrowAsync<IOException>(() => WorldFiles.SaveAsync(vm.CurrentWorld, phone, 1));
        File.ReadAllBytes(phone).ShouldBe(bytes);
        Directory.GetFiles(_folder.FullName, "phone.twld*").ShouldBe(sidecars);
    }, modded: true);

    [Test]
    public Task SavingOverAnotherWorldDoesNotKeepItsSidecar() => Run(async vm =>
    {
        string other = Path.Combine(_folder.FullName, "other.wld");
        string sidecar = Path.Combine(_folder.FullName, "other.twld");
        byte[] mods = [1, 2, 3];
        File.Copy(WorldPath, other);
        File.WriteAllBytes(sidecar, mods);
        (await vm.SaveWorldFileAsync(saveAs: other)).ShouldBeTrue();
        File.Exists(sidecar).ShouldBeFalse();
        File.ReadAllBytes(sidecar + ".TEdit").ShouldBe(mods);
    });

    [Test]
    public Task AWindowsPhoneWorldIsNotReplaced() => Run(async vm =>
    {
        string phone = Path.Combine(_folder.FullName, "phone.world");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "WorldFiles", "win-phone.world"), phone);
        var bytes = File.ReadAllBytes(phone);
        foreach (string path in new[] { phone, Path.Combine(_folder.FullName, "renamed.wld") })
        {
            if (path != phone) File.Copy(phone, path);
            var (world, error) = World.LoadWorld(path);
            error.ShouldBeNull();
            world.IsWinPhone.ShouldBeTrue();
            vm.CurrentFile = path;
            vm.CurrentWorld = world;
            (await vm.SaveUnattendedAsync()).ShouldBe("save_path_required");
            File.ReadAllBytes(path).ShouldBe(bytes);
        }
    });

    [Test]
    public Task OnlySavingAsAVersionConvertsAWindowsPhoneWorld() => Run(async vm =>
    {
        string phone = Path.Combine(_folder.FullName, "phone.world");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "WorldFiles", "win-phone.world"), phone);
        var state = WorldFileState.Read(phone);
        var (world, error) = World.LoadWorld(phone);
        error.ShouldBeNull();
        state.Track(world);
        vm.CurrentFile = phone;
        vm.CurrentWorld = world;

        world.Title = "Saved";
        await vm.SaveBeforeCloseAsync();
        Load(phone).ShouldBe((true, "Saved"));

        world.Title = "Script";
        using (vm.BeginWorldOperation("Script"))
            (await Task.Run(() => new ToolsApi(new WpfScriptToolsHost(vm, ProductionExecutionTests.Ui.Value)).Save())).ShouldBeTrue();
        Load(phone).ShouldBe((true, "Script"));

        world.Title = "Autosaved";
        (await vm.AutosaveAsync()).ShouldBeTrue();
        Load(Path.Combine(WorldViewModel.AutoSavePath, "phone.autosave")).ShouldBe((true, "Autosaved"));
        world.IsWinPhone.ShouldBeTrue();

        // Saving as a version converts. After that the open world is a desktop world.
        var bytes = File.ReadAllBytes(phone);
        string desktop = Path.Combine(_folder.FullName, "desktop.wld");
        (await vm.SaveWorldFileAsync(279, saveAs: desktop)).ShouldBeTrue();
        vm.CurrentFile.ShouldBe(desktop);
        Load(desktop).ShouldBe((false, "Autosaved"));
        world.Title = "Desktop";
        await vm.SaveBeforeCloseAsync();
        Load(desktop).ShouldBe((false, "Desktop"));
        File.ReadAllBytes(phone).ShouldBe(bytes);

        static (bool Phone, string Title) Load(string path)
        {
            var (saved, failure) = World.LoadWorld(path);
            failure.ShouldBeNull();
            return (saved.IsWinPhone, saved.Title);
        }
    });

    private Task Run(Func<WorldViewModel, Task> test, bool modded = false) =>
        ProductionExecutionTests.Ui.Value.InvokeAsync(async () =>
        {
            var source = ExecutionWorldFixture.Create();
            if (modded)
            {
                source.IsTModLoader = true;
                source.TwldData = new TwldData();
            }
            await World.SaveAsync(source, WorldPath);
            var state = WorldFileState.Read(WorldPath);
            var (world, error) = World.LoadWorld(WorldPath);
            error.ShouldBeNull();
            if (modded) world.TwldData.ShouldNotBeNull();
            state.Track(world);
            var vm = new WorldViewModel { IsAutoSaveEnabled = false, CurrentFile = WorldPath, CurrentWorld = world };
            vm.PixelMap = new PixelMapManager();
            vm.PixelMap.InitializeBuffers(world.TilesWide, world.TilesHigh);
            try { await test(vm); }
            finally { vm.CurrentWorld = null!; }
        }).Task.Unwrap().WaitAsync(TimeSpan.FromSeconds(60));
}
