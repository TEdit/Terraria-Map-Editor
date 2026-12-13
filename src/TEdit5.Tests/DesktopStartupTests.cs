using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using TEdit.Properties;
using TEdit.ViewModel;
using TEdit5.Editor;
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit5.Views;
using static TEdit5.Services.DesktopStartup;

namespace TEdit5.Tests;

public class DesktopStartupTests
{
    private sealed class LocalHost : IUpdateHost
    {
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
        public void Offer(string version, string tier = "stable", string? package = null)
        {
            Feeds["avalonia-linux-x64-" + tier] = () => Task.FromResult<UpdateOffer?>(new(
                package ?? PackageId("linux-x64"), Velopack.SemanticVersion.Parse(version),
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

    [Theory]
    [InlineData("5.3.0-beta.0", "5.3.0-beta.1")]
    [InlineData("5.3.0-beta.9", "5.3.0-beta.10")]
    public async Task InstalledBetaAcceptsNewerBetasAndStableButRejectsRepeatedAndOlderOffers(string installed, string newer)
    {
        var settings = new EditorPreferences { UpdateChannel = UpdateChannel.Beta, UpdateMode = UpdateMode.AutoDownload };
        var host = new LocalHost { InstalledVersion = Velopack.SemanticVersion.Parse(installed) };
        host.Offer("5.2.6");
        host.Offer(installed, "beta");
        await RunUpdateAsync(host, settings, "linux-x64", false, default);
        Assert.False(host.Badge);
        Assert.DoesNotContain(host.Events, e => e.StartsWith("download "));
        host.Offer(newer, "beta");
        await RunUpdateAsync(host, settings, "linux-x64", false, default);
        Assert.Contains("download " + newer, host.Events);
        host.Events.Clear();
        host.Offer("5.3.0");
        await RunUpdateAsync(host, settings, "linux-x64", false, default);
        Assert.Contains("download 5.3.0", host.Events);
        Assert.DoesNotContain("download " + newer, host.Events);
    }

    [Theory]
    [InlineData("5.3.0-beta.0+5e8021", "5.3-beta0")]
    [InlineData("5.3.0-beta.10", "5.3-beta10")]
    [InlineData("5.3.0-beta0+5e8021", "5.3-beta0")]
    [InlineData("5.3.0-beta10", "5.3-beta10")]
    [InlineData("5.3.0-beta01", "5.3.0-beta01")]
    [InlineData("5.3.0-beta.1.7", "5.3.0-beta.1.7")]
    [InlineData("5.3.1-beta0", "5.3.1-beta0")]
    [InlineData("5.3.0+release", "5.3.0")]
    [InlineData("6.0.0-rc.1+custom", "6.0.0-rc.1")]
    public void DisplayVersionUsesReleaseLabelsWithoutChangingManualOverrides(string version, string label)
    {
        Assert.Equal(label, MainWindowViewModel.FormatVersion(version));
    }

    [AvaloniaFact]
    public void WindowAndAboutShowTheSameBuildIncludingItsPrerelease()
    {
        var version = typeof(App).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
        var title = $"TEdit {MainWindowViewModel.FormatVersion(version)}";
        using var model = new MainWindowViewModel(new DocumentService(), new ToolSelectionViewModel([new ArrowTool()]));
        Assert.Equal(title, model.WindowTitle);
        var about = new AboutWindow();
        try { Assert.StartsWith(title + Environment.NewLine, about.FindControl<SelectableTextBlock>("Info")!.Text); }
        finally { about.Close(); }
        var world = new TEdit.Terraria.World(80, 100, "Example") { Tiles = new TEdit.Terraria.Tile[100, 80] };
        model.ReplaceDocument(new(world, model.ToolSelection, model.ToolSelection.TilePicker));
        Assert.Equal($"Example — {title}", model.WindowTitle);
    }

    [Fact]
    public void OnlyCompatibleInstalledPackagesChooseTheInitialChannel()
    {
        const string id = "TEditAvalonia.win-x64";
        const string channel = "avalonia-win-x64-beta";
        static UpdateChannel Installed(string package, string? feed) =>
            InstallationChannel(new Velopack.Locators.TestVelopackLocator(
                package, "5.2.6-beta.1.1", "packages", "app", "root", "Update.exe", feed), "win-x64");

        Assert.Equal(UpdateChannel.Beta, Installed(id, channel));
        Assert.Equal(UpdateChannel.Alpha, Installed(id, "avalonia-win-x64-alpha"));
        Assert.Equal(UpdateChannel.Stable, Installed(id, "avalonia-win-arm64-beta"));
        Assert.Equal(UpdateChannel.Stable, Installed(id, null));
        Assert.Equal(UpdateChannel.Stable, Installed("TEdit", channel));
        Assert.Equal(UpdateChannel.Stable, Installed("TEditAvalonia.win-arm64", channel));
        Assert.Equal(UpdateChannel.Stable, InstallationChannel(null, "win-x64"));
        Assert.Equal(UpdateChannel.Stable, new EditorPreferences().UpdateChannel);
        foreach (var choice in Enum.GetValues<UpdateChannel>())
        {
            var json = System.Text.Json.JsonSerializer.Serialize(new EditorPreferences { UpdateChannel = choice });
            Assert.Equal(choice, System.Text.Json.JsonSerializer.Deserialize<EditorPreferences>(json)!.UpdateChannel);
        }
    }

    [Theory]
    [InlineData("--veloapp-install")]
    [InlineData("--veloapp-updated")]
    [InlineData("--squirrel-install")]
    [InlineData("--squirrel-updated")]
    public void InstallerCallbacksBypassCommandWorkers(string command)
    {
        Assert.False(TEdit.Mcp.McpServerService.TryRunCommand([command, "5.2.6-beta.1.1"], out _));
    }

    [Fact]
    public async Task PortableAndForeignInstallationsNeverUsePackageFeeds()
    {
        var settings = new EditorPreferences();
        var host = new LocalHost { InstalledPackage = null };
        await RunUpdateAsync(host, settings, "linux-x64", false, default);
        Assert.Empty(host.Events);
        await RunUpdateAsync(host, settings, "linux-x64", true, default);
        Assert.Equal(new[] { "open releases" }, host.Events);
        host.Events.Clear();
        host.InstalledPackage = "TEdit";
        await RunUpdateAsync(host, settings, "linux-x64", true, default);
        Assert.Equal(new[] { Language.update_check_failed }, host.Events);
    }

    [Fact]
    public async Task HighestEligibleCompatibleVersionWinsEvenIfAnotherFeedFails()
    {
        var settings = new EditorPreferences { UpdateChannel = UpdateChannel.Alpha, UpdateMode = UpdateMode.AutoInstall };
        var host = new LocalHost { Consents = true };
        host.Offer("5.1.0", "stable");
        host.Offer("5.2.0-beta.2", "beta");
        host.Offer("5.3.0-alpha.1", "alpha", "TEdit");
        await RunUpdateAsync(host, settings, "linux-x64", false, default);
        Assert.Equal(new[] { "avalonia-linux-x64-stable False", "avalonia-linux-x64-beta True",
            "avalonia-linux-x64-alpha True", "download 5.2.0-beta.2", "confirm", "restart 5.2.0-beta.2" }, host.Events);
        Assert.True(host.Badge);
        host.Events.Clear();
        host.Feeds["avalonia-linux-x64-beta"] = () => throw new IOException();
        await RunUpdateAsync(host, settings, "linux-x64", false, default);
        Assert.Contains("restart 5.1.0", host.Events);
        Assert.Single(host.Errors);
    }

    [Fact]
    public async Task NotifyOnlyAndAutoDownloadHaveDifferentSideEffectsAndRespectDisabled()
    {
        var settings = new EditorPreferences { UpdateMode = UpdateMode.NotifyOnly };
        var host = new LocalHost();
        host.Offer("5.1.0");
        await RunUpdateAsync(host, settings, "linux-x64", false, default);
        Assert.Equal(new[] { "avalonia-linux-x64-stable False", Language.update_available_notify }, host.Events);
        Assert.True(host.Badge);
        host.Events.Clear();
        settings.UpdateMode = UpdateMode.AutoDownload;
        await RunUpdateAsync(host, settings, "linux-x64", false, default);
        Assert.Equal(new[] { "avalonia-linux-x64-stable False", "download 5.1.0", Language.update_downloaded_toast }, host.Events);
        host.Events.Clear();
        settings.UpdateMode = UpdateMode.Disabled;
        await RunUpdateAsync(host, settings, "linux-x64", false, default);
        Assert.Empty(host.Events);
        await RunUpdateAsync(host, settings, "linux-x64", true, default);
        Assert.Equal(new[] { Language.update_checking, "avalonia-linux-x64-stable False", "download 5.1.0", "confirm" }, host.Events);
    }

    [Fact]
    public async Task FailuresCannotAnnounceSuccessOrRestart()
    {
        var settings = new EditorPreferences();
        var host = new LocalHost { Consents = true };
        host.Feeds["avalonia-linux-x64-stable"] = () => throw new IOException();
        await RunUpdateAsync(host, settings, "linux-x64", true, default);
        Assert.Equal(Language.update_check_failed, host.Events.Last());
        host.Offer("5.1.0");
        host.OnDownload = _ => throw new InvalidDataException();
        await RunUpdateAsync(host, settings, "linux-x64", true, default);
        Assert.Equal(Language.update_check_failed, host.Events.Last());
        Assert.Null(host.Badge);
        Assert.DoesNotContain("confirm", host.Events);
        Assert.Equal(2, host.Errors.Count);
        host.Feeds.Clear();
        await RunUpdateAsync(host, settings, "linux-x64", true, default);
        Assert.Equal(Language.update_up_to_date, host.Events.Last());
        Assert.False(host.Badge);
    }

    [Fact]
    public async Task BusyEditorOrCancelledDownloadSuppressesRestart()
    {
        var settings = new EditorPreferences { UpdateMode = UpdateMode.AutoInstall };
        var host = new LocalHost { Consents = true, CanRestart = false };
        host.Offer("5.1.0");
        await RunUpdateAsync(host, settings, "linux-x64", false, default);
        Assert.Equal(Language.update_downloaded_toast, host.Events.Last());
        Assert.DoesNotContain("confirm", host.Events);
        host.CanRestart = true;
        host.Events.Clear();
        using var lifetime = new CancellationTokenSource();
        host.OnDownload = token => { lifetime.Cancel(); return Task.FromCanceled(token); };
        await RunUpdateAsync(host, settings, "linux-x64", true, lifetime.Token);
        Assert.Equal("download 5.1.0", host.Events.Last());
        Assert.Empty(host.Errors);
        host.OnDownload = _ => { settings.UpdateMode = UpdateMode.Disabled; return Task.CompletedTask; };
        await RunUpdateAsync(host, settings, "linux-x64", false, default);
        Assert.DoesNotContain("confirm", host.Events);
    }

    [Fact]
    public async Task ManualRequestIsSerializedBehindAutomaticCheck()
    {
        var settings = new EditorPreferences { UpdateMode = UpdateMode.NotifyOnly };
        var host = new LocalHost();
        var ready = new TaskCompletionSource<UpdateOffer?>(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Feeds["avalonia-linux-x64-stable"] = () => ready.Task;
        var first = RunUpdateAsync(host, settings, "linux-x64", false, default);
        var second = RunUpdateAsync(host, settings, "linux-x64", true, default);
        Assert.False(second.IsCompleted);
        ready.SetResult(null);
        await Task.WhenAll(first, second);
        Assert.Equal(new[] { "avalonia-linux-x64-stable False", Language.update_checking,
            "avalonia-linux-x64-stable False", Language.update_up_to_date }, host.Events);
    }

    [Fact]
    public void AutomaticActionsRespectModeAndPortablePreference()
    {
        foreach (var mode in Enum.GetValues<UpdateMode>())
        {
            Assert.Equal(UpdateAction.None, ActionFor(false, false, mode));
            Assert.Equal(UpdateAction.ReleasePage, ActionFor(true, false, mode));
            Assert.Equal(UpdateAction.Prompt, ActionFor(true, true, mode));
        }
        Assert.Equal(UpdateAction.None, ActionFor(false, true, UpdateMode.Disabled));
        Assert.Equal(UpdateAction.Notify, ActionFor(false, true, UpdateMode.NotifyOnly));
        Assert.Equal(UpdateAction.Download, ActionFor(false, true, UpdateMode.AutoDownload));
        Assert.Equal(UpdateAction.Prompt, ActionFor(false, true, UpdateMode.AutoInstall));
    }

    [Fact]
    public void UpdateFeedsAreScopedByFrameworkAndPlatform()
    {
        Assert.Equal(new[] { "avalonia-win-x64-stable" }, Channels(UpdateChannel.Stable, "win-x64"));
        Assert.Equal(new[] { "avalonia-linux-x64-stable", "avalonia-linux-x64-beta" },
            Channels(UpdateChannel.Beta, "linux-x64"));
        Assert.Equal(new[] { "avalonia-osx-arm64-stable", "avalonia-osx-arm64-beta", "avalonia-osx-arm64-alpha" },
            Channels(UpdateChannel.Alpha, "osx-arm64"));
        Assert.True(Compatible("TEditAvalonia.osx-arm64", "osx-arm64"));
        Assert.False(Compatible("TEdit", "win-x64"));
        Assert.False(Compatible("TEditAvalonia.win-arm64", "win-x64"));
        Assert.False(Compatible("TEditAvalonia.win-x64", "linux-x64"));
    }

    [AvaloniaFact]
    public async Task EmbeddedHostsNeverShowSplashOrStartUpdateOperations()
    {
        using var model = new MainWindowViewModel(new DocumentService(),
            new ToolSelectionViewModel([new ArrowTool(), new SelectTool(), new PencilTool()]));
        var window = new MainWindow { DataContext = model };
        try
        {
            model.Preferences.ShowSplashScreen = true;
            Assert.Null(ShowSplash(model.Preferences));
            await StartAsync(window, model);
            await CheckForUpdatesAsync(window, model);
            Assert.False(window.IsVisible);
        }
        finally { window.Close(); }
    }
}
