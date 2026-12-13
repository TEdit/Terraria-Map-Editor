using System.Net;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using TEdit.Properties;
using TEdit.ViewModel;
using TEdit5.Editor;
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit5.Views;
using TUnit.Assertions.Enums;
using Velopack.Locators;
using static TEdit5.Services.DesktopStartup;

namespace TEdit5.Tests;

public partial class DesktopStartupTests
{
    private sealed class NativeLocator(string rid, string updater, bool portable, string? channel = null)
        : TestVelopackLocator(PackageId(rid), "5.3.0-beta.1", "packages", "app", "root", updater,
            channel ?? $"avalonia-{rid}-beta")
    {
        public override bool IsPortable => portable;
    }

    [Test]
    [Arguments("win-x64", "Update.exe", false)]
    [Arguments("osx-x64", "/Applications/TEdit.app/Contents/MacOS/UpdateMac", true)]
    [Arguments("osx-arm64", "/Applications/TEdit.app/Contents/MacOS/UpdateMac", true)]
    [Arguments("linux-x64", "/tmp/.mount_TEdit/usr/bin/UpdateNix", true)]
    public async Task InstalledBundlesUseMatchingFeedsAndRespectSavedChannel(string rid, string updater, bool portable)
    {
        var locator = new NativeLocator(rid, updater, portable);
        await Assert.That(InstallationChannel(locator, rid)).IsEqualTo(UpdateChannel.Beta);
        var host = new LocalHost
        {
            Distribution = DistributionFor(locator, rid), InstalledPackage = locator.AppId,
            InstalledVersion = locator.CurrentlyInstalledVersion, Consents = true
        };
        var settings = new EditorPreferences { UpdateMode = UpdateMode.AutoInstall, UpdateChannel = UpdateChannel.Stable };
        host.Offer("5.3.0-beta.2", "beta", rid: rid);
        await RunUpdateAsync(host, settings, rid, false, default);
        await Assert.That(host.Events).IsEquivalentTo([$"avalonia-{rid}-stable False"], CollectionOrdering.Matching);
        host.Events.Clear();
        settings.UpdateChannel = UpdateChannel.Beta;
        await RunUpdateAsync(host, settings, rid, false, default);
        await Assert.That(host.Events).IsEquivalentTo([$"avalonia-{rid}-stable False", $"avalonia-{rid}-beta True",
            "download 5.3.0-beta.2", "confirm", "restart 5.3.0-beta.2"], CollectionOrdering.Matching);
        host.Events.Clear();
        host.Feeds[$"avalonia-{rid}-beta"] = () => throw new IOException();
        await RunUpdateAsync(host, settings, rid, true, default);
        await Assert.That(host.Events.Last()).IsEqualTo(Language.update_check_failed);
        await Assert.That(host.Events).DoesNotContain(e => e.StartsWith("ZIP"));
    }

    [Test]
    public async Task FlatpakAndIncompleteNativePackagesAreNeverZipUpdateTargets()
    {
        const string linux = "linux-x64";
        var appImage = new NativeLocator(linux, "/tmp/mount/usr/bin/UpdateNix", true);
        await Assert.That(DistributionFor(null, linux, "dev.tedit.TEdit")).IsEqualTo(Distribution.Flatpak);
        await Assert.That(DistributionFor(appImage, linux, flatpakInfo: true)).IsEqualTo(Distribution.Flatpak);
        await Assert.That(DistributionFor(null, linux, processPath: "/tmp/mount/usr/bin/TEdit5", appImage: "/opt/TEdit.AppImage"))
            .IsEqualTo(Distribution.Unsupported);
        await Assert.That(DistributionFor(null, "osx-arm64", processPath: "/Applications/TEdit.app/Contents/MacOS/TEdit5"))
            .IsEqualTo(Distribution.Unsupported);
        await Assert.That(DistributionFor(appImage, "osx-x64")).IsEqualTo(Distribution.Unsupported);
        await Assert.That(DistributionFor(new NativeLocator(linux, "Update.exe", true), linux)).IsEqualTo(Distribution.Unsupported);
        await Assert.That(DistributionFor(new NativeLocator(linux, "/usr/bin/UpdateNix", true, "avalonia-win-x64-beta"), linux))
            .IsEqualTo(Distribution.Unsupported);
    }

    private sealed class MetadataHandler(string json, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            request.Method.ShouldBe(HttpMethod.Get);
            request.RequestUri!.GetLeftPart(UriPartial.Path).ShouldBe("https://api.github.com/repos/TEdit/Terraria-Map-Editor/releases");
            request.Headers.Authorization.ShouldBeNull();
            request.Headers.UserAgent.ShouldNotBeEmpty();
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(json) });
        }
    }

    private static object Release(string tag, string rid = "linux-x64", bool draft = false, bool? prerelease = null,
        string? asset = null, string? url = null, string state = "uploaded", int size = 1024)
    {
        var name = asset ?? $"TEditAvalonia-{tag}-{rid}.zip";
        var link = url ?? $"https://github.com/TEdit/Terraria-Map-Editor/releases/download/{tag}/{name}";
        return new { tag_name = tag, draft, prerelease = prerelease ?? tag.Contains('-'),
            assets = new[] { new { name, state, size, browser_download_url = link } } };
    }

    [Test]
    [Arguments("win-x64")]
    [Arguments("osx-x64")]
    [Arguments("osx-arm64")]
    [Arguments("linux-x64")]
    public async Task ZipStartupNotifiesWithExactAssetAndManualCheckWorksWhenDisabled(string rid)
    {
        using var client = new HttpClient(new MetadataHandler(JsonSerializer.Serialize(new[] { Release("5.3-beta2", rid) })));
        var host = new LocalHost
        {
            Distribution = DistributionFor(null, rid), InstalledPackage = null,
            ZipLookup = (tier, ct) => PortableUpdates.CheckAsync(rid, "5.3-beta1", tier, ct, client)
        };
        var settings = new EditorPreferences { UpdateMode = UpdateMode.Disabled, UpdateChannel = UpdateChannel.Beta };
        await RunUpdateAsync(host, settings, rid, false, default);
        await Assert.That(host.Events).IsEmpty();
        await RunUpdateAsync(host, settings, rid, true, default);
        await Assert.That(host.Events).IsEquivalentTo([Language.update_checking, "ZIP Beta", "notify 5.3-beta2"],
            CollectionOrdering.Matching);
        await Assert.That(host.Notified!.Download.AbsoluteUri).IsEqualTo(
            $"https://github.com/TEdit/Terraria-Map-Editor/releases/download/5.3-beta2/TEditAvalonia-5.3-beta2-{rid}.zip");
        foreach (var mode in new[] { UpdateMode.AutoInstall, UpdateMode.AutoDownload, UpdateMode.NotifyOnly })
        {
            settings.UpdateMode = mode;
            host.Events.Clear();
            await RunUpdateAsync(host, settings, rid, false, default);
            await Assert.That(host.Events).IsEquivalentTo(["ZIP Beta", "notify 5.3-beta2"], CollectionOrdering.Matching);
        }
        host.Events.Clear();
        settings.UpdateChannel = UpdateChannel.Stable;
        await RunUpdateAsync(host, settings, rid, true, default);
        await Assert.That(host.Events.Last()).IsEqualTo(Language.update_up_to_date);
        await Assert.That(host.Badge).IsFalse();
    }

    [Test]
    public async Task ZipSelectionOrdersNumericVersionsAndFiltersByTier()
    {
        using var client = new HttpClient(new MetadataHandler(JsonSerializer.Serialize(new[]
        {
            Release("5.4-alpha2"), Release("5.3-beta10"), Release("5.3-beta9"), Release("5.2.7")
        })));
        Task<PortableRelease?> Find(string current, UpdateChannel channel) =>
            PortableUpdates.CheckAsync("linux-x64", current, channel, default, client);
        await Assert.That(PortableUpdates.ChannelFor("5.3-beta2")).IsEqualTo(UpdateChannel.Beta);
        await Assert.That(PortableUpdates.ChannelFor("5.3.0-alpha.1")).IsEqualTo(UpdateChannel.Alpha);
        await Assert.That(PortableUpdates.ChannelFor("5.3.0")).IsEqualTo(UpdateChannel.Stable);
        await Assert.That((await Find("5.2.6", UpdateChannel.Stable))!.Version).IsEqualTo("5.2.7");
        await Assert.That((await Find("5.3-beta9", UpdateChannel.Beta))!.Version).IsEqualTo("5.3-beta10");
        await Assert.That(await Find("5.3.0-beta.10", UpdateChannel.Beta)).IsNull();
        await Assert.That((await Find("5.3-beta10", UpdateChannel.Alpha))!.Version).IsEqualTo("5.4.0-alpha.2");
    }

    [Test]
    public async Task ZipSelectionRejectsForeignAssetsDraftsPartialUploadsAndRedirects()
    {
        using var client = new HttpClient(new MetadataHandler(JsonSerializer.Serialize(new[]
        {
            Release("5.3-beta3", "osx-x64"), Release("5.3-beta3", "osx-arm64"), Release("5.3-beta3", "win-x64"),
            Release("5.3-beta3", draft: true), Release("5.3-beta3", asset: "TEdit-5.3-beta3.zip"),
            Release("5.3-beta3", asset: "TEditAvalonia-5.3-beta3-linux-x64.flatpak"), Release("5.3-beta3", size: 0),
            Release("5.3-beta3", state: "starter"), Release("5.3-beta3", url: "https://example.org/a.zip"),
            Release("5.3-beta3", asset: "TEditAvalonia-5.3-beta2-linux-x64.zip"), Release("5.3-beta3/../x"),
            Release("5.3.1", prerelease: true), Release("5.3.0-beta.1"), Release("5.3.0-beta.0")
        })));
        await Assert.That(await PortableUpdates.CheckAsync("linux-x64", "5.3-beta1", UpdateChannel.Alpha, default, client)).IsNull();
    }

    [Test]
    public async Task ZipFailuresCancellationAndChangedPreferencesCannotAnnounceAnOffer()
    {
        const string rid = "linux-x64";
        var settings = new EditorPreferences { UpdateChannel = UpdateChannel.Beta };
        var host = new LocalHost { Distribution = Distribution.Zip };
        using var unavailable = new HttpClient(new MetadataHandler("{}", HttpStatusCode.TooManyRequests));
        host.ZipLookup = (tier, token) => PortableUpdates.CheckAsync(rid, "5.3-beta1", tier, token, unavailable);
        await RunUpdateAsync(host, settings, rid, false, default);
        await Assert.That(host.Events).IsEquivalentTo(["ZIP Beta"], CollectionOrdering.Matching);
        await RunUpdateAsync(host, settings, rid, true, default);
        await Assert.That(host.Events.Last()).IsEqualTo(Language.update_check_failed);
        await Assert.That(host.Errors.Count).IsEqualTo(2);
        host.Events.Clear();
        using var lifetime = new CancellationTokenSource();
        host.ZipLookup = (_, token) => { lifetime.Cancel(); return Task.FromCanceled<PortableRelease?>(token); };
        await RunUpdateAsync(host, settings, rid, false, lifetime.Token);
        await Assert.That(host.Errors.Count).IsEqualTo(2);
        host.ZipLookup = (_, _) =>
        {
            settings.UpdateChannel = UpdateChannel.Stable;
            return Task.FromResult<PortableRelease?>(new("5.3-beta2", new Uri(Repository)));
        };
        await RunUpdateAsync(host, settings, rid, false, default);
        await Assert.That(host.Notified).IsNull();
        await Assert.That(host.Badge).IsNull();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task PortableBadgeFitsBesideCompactMenuAndClearsWhenOfferExpires()
    {
        using var model = new MainWindowViewModel(new DocumentService(), new ToolSelectionViewModel([new ArrowTool()]));
        var window = new MainWindow { Width = 800, Height = 500, DataContext = model };
        try
        {
            window.Show();
            var badge = window.FindControl<Button>("UpdateBadge")!;
            var menu = window.FindControl<Menu>("MainMenu")!;
            window.ShowPortableUpdate(new("5.3-beta10", new Uri(Repository)));
            window.UpdateLayout();
            await Assert.That(badge.IsVisible).IsTrue();
            await Assert.That(AutomationProperties.GetName(badge)).IsEqualTo(
                string.Format(Language.update_download_version, "5.3-beta10"));
            await Assert.That(badge.Bounds.Width > 0 && badge.Bounds.Right <= window.ClientSize.Width).IsTrue();
            await Assert.That(menu.Bounds.Width > 0 && menu.Bounds.Right <= badge.Bounds.Left).IsTrue();
            window.SetUpdateAvailable(false);
            await Assert.That(badge.IsVisible).IsFalse();
            await Assert.That(badge.Content).IsEqualTo(Language.menu_file_update);
            await Assert.That(ToolTip.GetTip(badge)).IsNull();
        }
        finally { window.Close(); }
    }
}
