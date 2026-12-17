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
        vm.CurrentWorld.PropertyChanged += Change;
        try { (await vm.SaveUnattendedAsync()).ShouldBe("file_changed"); }
        finally { vm.CurrentWorld.PropertyChanged -= Change; }
        File.ReadAllBytes(changed).ShouldBe(external);
        File.ReadAllBytes(other).ShouldBe(untouched);
        Directory.GetFiles(_folder.FullName, "*.tmp").ShouldBeEmpty();
    }, modded: true);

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
            (await Task.Run(() => new ToolsApi(vm).Save())).ShouldBeTrue();
        Load(phone).ShouldBe((true, "Script"));

        world.Title = "Autosaved";
        (await vm.AutosaveAsync()).ShouldBeTrue();
        Load(Path.Combine(WorldViewModel.AutoSavePath, "phone.autosave")).ShouldBe((true, "Autosaved"));
        world.IsWinPhone.ShouldBeTrue();

        // Saving as a version converts. After that the open world is a desktop world.
        var bytes = File.ReadAllBytes(phone);
        string desktop = Path.Combine(_folder.FullName, "desktop.wld");
        vm.CurrentFile = desktop;
        (await vm.SaveWorldFileAsync(279)).ShouldBeTrue();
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
