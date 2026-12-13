using TUnit.Assertions.Enums;
using System.Reflection;
using Avalonia.Controls;
using TEdit.Properties;
using TEdit.ViewModel;
using TEdit5.Editor;
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit5.Views;
using static TEdit5.Services.DesktopStartup;

namespace TEdit5.Tests;

public partial class DesktopStartupTests
{
    private sealed class LocalHost : IUpdateHost
    {
        public Distribution Distribution { get; set; } = Distribution.Installed;
        public Func<UpdateChannel, CancellationToken, Task<PortableRelease?>>? ZipLookup { get; set; }
        public PortableRelease? Notified { get; private set; }
        public Task<PortableRelease?> CheckZipAsync(UpdateChannel tier, CancellationToken cancellation)
        {
            Events.Add("ZIP " + tier);
            return ZipLookup!(tier, cancellation);
        }
        public void NotifyZip(PortableRelease release)
        {
            Notified = release;
            Events.Add("notify " + release.Version);
        }
        public string? InstalledPackage { get; set; } = PackageId("linux-x64");
        public Velopack.SemanticVersion? InstalledVersion { get; init; }
        public bool CanRestart { get; set; } = true;
        public bool Consents { get; set; }
        public bool? Badge { get; set; }
        public List<string> Events { get; } = [];
        public Dictionary<string, Func<Task<UpdateOffer?>>> Feeds { get; } = [];
        public List<Exception> Errors { get; } = [];
        public Func<CancellationToken, Task>? OnDownload { get; set; }
        public Task<UpdateOffer?> CheckAsync(string channel, bool prerelease)
        {
            Events.Add($"{channel} {prerelease}");
            return Feeds.TryGetValue(channel, out var read) ? read() : Task.FromResult<UpdateOffer?>(null);
        }
        public void Offer(string version, string tier = "stable", string? package = null, string rid = "linux-x64")
        {
            Feeds[$"avalonia-{rid}-" + tier] = () => Task.FromResult<UpdateOffer?>(new(
                package ?? PackageId(rid), Velopack.SemanticVersion.Parse(version),
                token =>
                {
                    Events.Add("download " + version);
                    return OnDownload?.Invoke(token) ?? Task.CompletedTask;
                },
                () => Events.Add("restart " + version)));
        }
        public void OpenReleasePage() => Events.Add("open releases");
        public void SetBadge(bool value) => Badge = value;
        public void Notify(string message) => Events.Add(message);
        public void Record(Exception error) => Errors.Add(error);
        public Task<bool> ConfirmRestartAsync()
        {
            Events.Add("confirm");
            return Task.FromResult(Consents);
        }
        public Task RestartAsync(Action schedule)
        {
            schedule();
            return Task.CompletedTask;
        }
    }

    [Test]
    [Arguments("5.3.0-beta.0", "5.3.0-beta.1")]
    [Arguments("5.3.0-beta.9", "5.3.0-beta.10")]
    public async Task InstalledBetaAcceptsNewerBetasAndStableButRejectsRepeatedAndOlderOffers(string installed, string newer)
    {
        var settings = new EditorPreferences { UpdateChannel = UpdateChannel.Beta, UpdateMode = UpdateMode.AutoDownload };
        var host = new LocalHost { InstalledVersion = Velopack.SemanticVersion.Parse(installed) };
        host.Offer("5.2.6");
        host.Offer(installed, "beta");
        await RunUpdateAsync(host, settings, "linux-x64", false, default);
        await Assert.That(host.Badge).IsFalse();
        await Assert.That(host.Events).DoesNotContain(e => e.StartsWith("download "));
        host.Offer(newer, "beta");
        await RunUpdateAsync(host, settings, "linux-x64", false, default);
        await Assert.That(host.Events).Contains("download " + newer);
        host.Events.Clear();
        host.Offer("5.3.0");
        await RunUpdateAsync(host, settings, "linux-x64", false, default);
        await Assert.That(host.Events).Contains("download 5.3.0");
        await Assert.That(host.Events).DoesNotContain("download " + newer);
    }

    [Test]
    [Arguments("5.3.0-beta.0+5e8021", "5.3-beta0")]
    [Arguments("5.3.0-beta.10", "5.3-beta10")]
    [Arguments("5.3.0-beta0+5e8021", "5.3-beta0")]
    [Arguments("5.3.0-beta10", "5.3-beta10")]
    [Arguments("5.3.0-beta01", "5.3.0-beta01")]
    [Arguments("5.3.0-beta.1.7", "5.3.0-beta.1.7")]
    [Arguments("5.3.1-beta0", "5.3.1-beta0")]
    [Arguments("5.3.0+release", "5.3.0")]
    [Arguments("6.0.0-rc.1+custom", "6.0.0-rc.1")]
    public async Task DisplayVersionUsesReleaseLabelsWithoutChangingManualOverrides(string version, string label)
    {
        await Assert.That(MainWindowViewModel.FormatVersion(version)).IsEqualTo(label);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task WindowAndAboutShowTheSameBuildIncludingItsPrerelease()
    {
        var version = typeof(App).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
        var title = $"TEdit {MainWindowViewModel.FormatVersion(version)}";
        using var model = new MainWindowViewModel(new DocumentService(), new ToolSelectionViewModel([new ArrowTool()]));
        await Assert.That(model.WindowTitle).IsEqualTo(title);
        var about = new AboutWindow();
        try { await Assert.That(about.FindControl<SelectableTextBlock>("Info")!.Text).StartsWith(title + Environment.NewLine); }
        finally { about.Close(); }
        var world = new TEdit.Terraria.World(80, 100, "Example") { Tiles = new TEdit.Terraria.Tile[100, 80] };
        model.ReplaceDocument(new(world, model.ToolSelection, model.ToolSelection.TilePicker));
        await Assert.That(model.WindowTitle).IsEqualTo($"Example — {title}");
    }

    [Test]
    public async Task OnlyCompatibleInstalledPackagesChooseTheInitialChannel()
    {
        const string id = "TEditAvalonia.win-x64";
        const string channel = "avalonia-win-x64-beta";
        static UpdateChannel Installed(string package, string? feed) =>
            InstallationChannel(new Velopack.Locators.TestVelopackLocator(
                package, "5.2.6-beta.1.1", "packages", "app", "root", "Update.exe", feed), "win-x64");

        await Assert.That(Installed(id, channel)).IsEqualTo(UpdateChannel.Beta);
        await Assert.That(Installed(id, "avalonia-win-x64-alpha")).IsEqualTo(UpdateChannel.Alpha);
        await Assert.That(Installed(id, "avalonia-win-arm64-beta")).IsEqualTo(UpdateChannel.Stable);
        await Assert.That(Installed(id, null)).IsEqualTo(UpdateChannel.Stable);
        await Assert.That(Installed("TEdit", channel)).IsEqualTo(UpdateChannel.Stable);
        await Assert.That(Installed("TEditAvalonia.win-arm64", channel)).IsEqualTo(UpdateChannel.Stable);
        await Assert.That(InstallationChannel(null, "win-x64")).IsEqualTo(UpdateChannel.Stable);
        await Assert.That(new EditorPreferences().UpdateChannel).IsEqualTo(UpdateChannel.Stable);
        foreach (var choice in Enum.GetValues<UpdateChannel>())
        {
            var json = System.Text.Json.JsonSerializer.Serialize(new EditorPreferences { UpdateChannel = choice });
            await Assert.That(System.Text.Json.JsonSerializer.Deserialize<EditorPreferences>(json)!.UpdateChannel).IsEqualTo(choice);
        }
    }

    [Test]
    [Arguments("--veloapp-install")]
    [Arguments("--veloapp-updated")]
    [Arguments("--squirrel-install")]
    [Arguments("--squirrel-updated")]
    public async Task InstallerCallbacksBypassCommandWorkers(string command)
    {
        await Assert.That(TEdit.Mcp.McpServerService.TryRunCommand([command, "5.2.6-beta.1.1"], out _)).IsFalse();
    }

    [Test]
    public async Task FlatpakAndForeignInstallationsNeverUsePackageFeeds()
    {
        var settings = new EditorPreferences();
        var host = new LocalHost { Distribution = Distribution.Flatpak, InstalledPackage = null };
        await RunUpdateAsync(host, settings, "linux-x64", false, default);
        await Assert.That(host.Events).IsEmpty();
        await RunUpdateAsync(host, settings, "linux-x64", true, default);
        await Assert.That(host.Events).IsEquivalentTo(new[] { "open releases" }, CollectionOrdering.Matching);
        host.Events.Clear();
        host.Distribution = Distribution.Installed;
        host.InstalledPackage = "TEdit";
        await RunUpdateAsync(host, settings, "linux-x64", true, default);
        await Assert.That(host.Events).IsEquivalentTo(new[] { Language.update_check_failed }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task HighestEligibleCompatibleVersionWinsEvenIfAnotherFeedFails()
    {
        var settings = new EditorPreferences { UpdateChannel = UpdateChannel.Alpha, UpdateMode = UpdateMode.AutoInstall };
        var host = new LocalHost { Consents = true };
        host.Offer("5.1.0", "stable");
        host.Offer("5.2.0-beta.2", "beta");
        host.Offer("5.3.0-alpha.1", "alpha", "TEdit");
        await RunUpdateAsync(host, settings, "linux-x64", false, default);
        await Assert.That(host.Events).IsEquivalentTo(new[] { "avalonia-linux-x64-stable False", "avalonia-linux-x64-beta True",
            "avalonia-linux-x64-alpha True", "download 5.2.0-beta.2", "confirm", "restart 5.2.0-beta.2" }, CollectionOrdering.Matching);
        await Assert.That(host.Badge).IsTrue();
        host.Events.Clear();
        host.Feeds["avalonia-linux-x64-beta"] = () => throw new IOException();
        await RunUpdateAsync(host, settings, "linux-x64", false, default);
        await Assert.That(host.Events).Contains("restart 5.1.0");
        await Assert.That(host.Errors).HasSingleItem();
    }

    [Test]
    public async Task NotifyOnlyAndAutoDownloadHaveDifferentSideEffectsAndRespectDisabled()
    {
        var settings = new EditorPreferences { UpdateMode = UpdateMode.NotifyOnly };
        var host = new LocalHost();
        host.Offer("5.1.0");
        await RunUpdateAsync(host, settings, "linux-x64", false, default);
        await Assert.That(host.Events).IsEquivalentTo(new[] { "avalonia-linux-x64-stable False", Language.update_available_notify }, CollectionOrdering.Matching);
        await Assert.That(host.Badge).IsTrue();
        host.Events.Clear();
        settings.UpdateMode = UpdateMode.AutoDownload;
        await RunUpdateAsync(host, settings, "linux-x64", false, default);
        await Assert.That(host.Events).IsEquivalentTo(new[] { "avalonia-linux-x64-stable False", "download 5.1.0", Language.update_downloaded_toast }, CollectionOrdering.Matching);
        host.Events.Clear();
        settings.UpdateMode = UpdateMode.Disabled;
        await RunUpdateAsync(host, settings, "linux-x64", false, default);
        await Assert.That(host.Events).IsEmpty();
        await RunUpdateAsync(host, settings, "linux-x64", true, default);
        await Assert.That(host.Events).IsEquivalentTo(new[] { Language.update_checking, "avalonia-linux-x64-stable False", "download 5.1.0", "confirm" }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task FailuresCannotAnnounceSuccessOrRestart()
    {
        var settings = new EditorPreferences();
        var host = new LocalHost { Consents = true };
        host.Feeds["avalonia-linux-x64-stable"] = () => throw new IOException();
        await RunUpdateAsync(host, settings, "linux-x64", true, default);
        await Assert.That(host.Events.Last()).IsEqualTo(Language.update_check_failed);
        host.Offer("5.1.0");
        host.OnDownload = _ => throw new InvalidDataException();
        await RunUpdateAsync(host, settings, "linux-x64", true, default);
        await Assert.That(host.Events.Last()).IsEqualTo(Language.update_check_failed);
        await Assert.That(host.Badge).IsNull();
        await Assert.That(host.Events).DoesNotContain("confirm");
        await Assert.That(host.Errors.Count).IsEqualTo(2);
        host.Feeds.Clear();
        await RunUpdateAsync(host, settings, "linux-x64", true, default);
        await Assert.That(host.Events.Last()).IsEqualTo(Language.update_up_to_date);
        await Assert.That(host.Badge).IsFalse();
    }

    [Test]
    public async Task BusyEditorOrCancelledDownloadSuppressesRestart()
    {
        var settings = new EditorPreferences { UpdateMode = UpdateMode.AutoInstall };
        var host = new LocalHost { Consents = true, CanRestart = false };
        host.Offer("5.1.0");
        await RunUpdateAsync(host, settings, "linux-x64", false, default);
        await Assert.That(host.Events.Last()).IsEqualTo(Language.update_downloaded_toast);
        await Assert.That(host.Events).DoesNotContain("confirm");
        host.CanRestart = true;
        host.Events.Clear();
        using var lifetime = new CancellationTokenSource();
        host.OnDownload = token => { lifetime.Cancel(); return Task.FromCanceled(token); };
        await RunUpdateAsync(host, settings, "linux-x64", true, lifetime.Token);
        await Assert.That(host.Events.Last()).IsEqualTo("download 5.1.0");
        await Assert.That(host.Errors).IsEmpty();
        host.OnDownload = _ => { settings.UpdateMode = UpdateMode.Disabled; return Task.CompletedTask; };
        await RunUpdateAsync(host, settings, "linux-x64", false, default);
        await Assert.That(host.Events).DoesNotContain("confirm");
    }

    [Test]
    public async Task ManualRequestIsSerializedBehindAutomaticCheck()
    {
        var settings = new EditorPreferences { UpdateMode = UpdateMode.NotifyOnly };
        var host = new LocalHost();
        var ready = new TaskCompletionSource<UpdateOffer?>(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Feeds["avalonia-linux-x64-stable"] = () => ready.Task;
        var first = RunUpdateAsync(host, settings, "linux-x64", false, default);
        var second = RunUpdateAsync(host, settings, "linux-x64", true, default);
        await Assert.That(second.IsCompleted).IsFalse();
        ready.SetResult(null);
        await Task.WhenAll(first, second);
        await Assert.That(host.Events).IsEquivalentTo(new[] { "avalonia-linux-x64-stable False", Language.update_checking,
            "avalonia-linux-x64-stable False", Language.update_up_to_date }, CollectionOrdering.Matching);
    }

    [Test]
    public async Task AutomaticActionsRespectModeAndPortablePreference()
    {
        foreach (var mode in Enum.GetValues<UpdateMode>())
        {
            await Assert.That(ActionFor(false, Distribution.Flatpak, mode)).IsEqualTo(UpdateAction.None);
            await Assert.That(ActionFor(true, Distribution.Flatpak, mode)).IsEqualTo(UpdateAction.ReleasePage);
            await Assert.That(ActionFor(false, Distribution.Zip, mode)).IsEqualTo(
                mode == UpdateMode.Disabled ? UpdateAction.None : UpdateAction.CheckZip);
            await Assert.That(ActionFor(true, Distribution.Zip, mode)).IsEqualTo(UpdateAction.CheckZip);
            await Assert.That(ActionFor(true, Distribution.Installed, mode)).IsEqualTo(UpdateAction.Prompt);
        }
        await Assert.That(ActionFor(false, Distribution.Installed, UpdateMode.Disabled)).IsEqualTo(UpdateAction.None);
        await Assert.That(ActionFor(false, Distribution.Installed, UpdateMode.NotifyOnly)).IsEqualTo(UpdateAction.Notify);
        await Assert.That(ActionFor(false, Distribution.Installed, UpdateMode.AutoDownload)).IsEqualTo(UpdateAction.Download);
        await Assert.That(ActionFor(false, Distribution.Installed, UpdateMode.AutoInstall)).IsEqualTo(UpdateAction.Prompt);
    }

    [Test]
    public async Task UpdateFeedsAreScopedByFrameworkAndPlatform()
    {
        await Assert.That(Channels(UpdateChannel.Stable, "win-x64")).IsEquivalentTo(new[] { "avalonia-win-x64-stable" }, CollectionOrdering.Matching);
        await Assert.That(Channels(UpdateChannel.Beta, "linux-x64")).IsEquivalentTo(new[] { "avalonia-linux-x64-stable", "avalonia-linux-x64-beta" }, CollectionOrdering.Matching);
        await Assert.That(Channels(UpdateChannel.Alpha, "osx-arm64")).IsEquivalentTo(new[] { "avalonia-osx-arm64-stable", "avalonia-osx-arm64-beta", "avalonia-osx-arm64-alpha" }, CollectionOrdering.Matching);
        await Assert.That(Compatible("TEditAvalonia.osx-arm64", "osx-arm64")).IsTrue();
        await Assert.That(Compatible("TEdit", "win-x64")).IsFalse();
        await Assert.That(Compatible("TEditAvalonia.win-arm64", "win-x64")).IsFalse();
        await Assert.That(Compatible("TEditAvalonia.win-x64", "linux-x64")).IsFalse();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task EmbeddedHostsNeverShowSplashOrStartUpdateOperations()
    {
        using var model = new MainWindowViewModel(new DocumentService(),
            new ToolSelectionViewModel([new ArrowTool(), new SelectTool(), new PencilTool()]));
        var window = new MainWindow { DataContext = model };
        try
        {
            model.Preferences.ShowSplashScreen = true;
            await Assert.That(ShowSplash(model.Preferences)).IsNull();
            await StartAsync(window, model);
            await CheckForUpdatesAsync(window, model);
            await Assert.That(window.IsVisible).IsFalse();
        }
        finally { window.Close(); }
    }
}
