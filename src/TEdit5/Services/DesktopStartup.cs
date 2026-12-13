using System;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using TEdit.Properties;
using TEdit.ViewModel;
using TEdit5.ViewModels;
using TEdit5.Views;
using Velopack;
using Velopack.Locators;
using Velopack.Sources;

namespace TEdit5.Services;

internal static class DesktopStartup
{
    private const string Repository = "https://github.com/TEdit/Terraria-Map-Editor";
    private static readonly SemaphoreSlim UpdateLock = new(1, 1);
    private static bool Standalone => Assembly.GetEntryAssembly() == typeof(App).Assembly;

    internal static Window? ShowSplash(EditorPreferences preferences)
    {
        if (!Standalone || !preferences.ShowSplashScreen) return null;
        using var source = AssetLoader.Open(new Uri("avares://TEdit5/Assets/te5-logo.png"));
        var bitmap = new Bitmap(source);
        var splash = new Window
        {
            Title = MainWindowViewModel.ProductTitle, Width = 280, Height = 280,
            ShowInTaskbar = false, ShowActivated = false, WindowDecorations = WindowDecorations.None,
            CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Background = Brushes.Transparent, TransparencyLevelHint = [WindowTransparencyLevel.Transparent],
            Content = new Image { Source = bitmap, Stretch = Stretch.Uniform }
        };
        splash.Closed += (_, _) => bitmap.Dispose();
        splash.Show();
        return splash;
    }

    internal static Task StartAsync(MainWindow owner, MainWindowViewModel model)
    {
        if (Standalone && model.Preferences.UpdateMode != UpdateMode.Disabled)
            _ = CheckAsync(owner, model, false);
        return Task.CompletedTask;
    }

    internal static Task CheckForUpdatesAsync(MainWindow owner, MainWindowViewModel model) =>
        Standalone ? CheckAsync(owner, model, true) : Task.CompletedTask;

    // Installed builds use dedicated per-platform package identities and release feeds.
    // Never query a legacy desktop feed, even when looking for a newer stable build.
    internal static string PackageId(string rid) => $"TEditAvalonia.{rid}";
    private static string ChannelName(UpdateChannel channel, string rid) =>
        $"avalonia-{rid}-{channel.ToString().ToLowerInvariant()}";

    internal static string[] Channels(UpdateChannel tier, string rid) =>
        Enum.GetValues<UpdateChannel>().Where(channel => channel <= tier)
            .Select(channel => ChannelName(channel, rid)).ToArray();

    // A stored channel overrides this default during JSON deserialization. An installed
    // beta must be able to discover subsequent betas even before a stable feed exists.
    internal static UpdateChannel DefaultUpdateChannel() => Standalone
        ? InstallationChannel(VelopackLocator.Current, RuntimeInformation.RuntimeIdentifier)
        : UpdateChannel.Stable;

    internal static UpdateChannel InstallationChannel(IVelopackLocator? locator, string rid)
    {
        if (locator?.CurrentlyInstalledVersion == null || locator.IsPortable || !Compatible(locator.AppId, rid))
            return UpdateChannel.Stable;
        return Enum.GetValues<UpdateChannel>().FirstOrDefault(
            channel => ChannelName(channel, rid) == locator.Channel, UpdateChannel.Stable);
    }

    internal static bool Compatible(string? package, string rid) =>
        string.Equals(package, PackageId(rid), StringComparison.OrdinalIgnoreCase);

    internal enum UpdateAction { None, ReleasePage, Notify, Download, Prompt }
    internal static UpdateAction ActionFor(bool manual, bool installed, UpdateMode mode)
    {
        if (!installed) return manual ? UpdateAction.ReleasePage : UpdateAction.None;
        if (manual) return UpdateAction.Prompt;
        return mode switch
        {
            UpdateMode.NotifyOnly => UpdateAction.Notify,
            UpdateMode.AutoDownload => UpdateAction.Download,
            UpdateMode.AutoInstall => UpdateAction.Prompt,
            _ => UpdateAction.None
        };
    }

    internal sealed record UpdateOffer(string Package, SemanticVersion Version,
        Func<CancellationToken, Task> DownloadAsync, Action ScheduleRestart);

    internal interface IUpdateHost
    {
        string? InstalledPackage { get; }
        SemanticVersion? InstalledVersion { get; }
        bool CanRestart { get; }
        Task<UpdateOffer?> CheckAsync(string channel, bool prerelease);
        void OpenReleasePage();
        void SetBadge(bool available);
        void Notify(string message);
        void Record(Exception error);
        Task<bool> ConfirmRestartAsync();
        Task RestartAsync(Action schedule);
    }

    private sealed class UpdateHost(MainWindow owner, MainWindowViewModel model, string rid) : IUpdateHost
    {
        private readonly UpdateManager _stable = Manager(Channels(UpdateChannel.Stable, rid)[0], false);
        private static UpdateManager Manager(string channel, bool prerelease) => new(
            new GithubSource(Repository, null, prerelease),
            new UpdateOptions { ExplicitChannel = channel, MaximumDeltasBeforeFallback = 0 });

        public string? InstalledPackage => _stable.IsInstalled && !_stable.IsPortable ? _stable.AppId : null;
        public SemanticVersion? InstalledVersion => _stable.CurrentVersion;
        public bool CanRestart => owner.IsVisible && model.IsIdle && model.SelectedDocument?.Paste == null;

        public async Task<UpdateOffer?> CheckAsync(string channel, bool prerelease)
        {
            var manager = prerelease ? Manager(channel, true) : _stable;
            var update = await manager.CheckForUpdatesAsync();
            if (update == null || update.IsDowngrade) return null;
            var release = update.TargetFullRelease;
            return new UpdateOffer(release.PackageId, release.Version,
                token => manager.DownloadUpdatesAsync(update, null, token),
                () => manager.WaitExitThenApplyUpdates(release, silent: false, restart: true));
        }

        public void OpenReleasePage() => Process.Start(new ProcessStartInfo(Repository + "/releases") { UseShellExecute = true });
        public void SetBadge(bool available) => owner.SetUpdateAvailable(available);
        public void Notify(string message) => owner.ShowUpdateNotice(message);
        public void Record(Exception error) => DesktopDiagnostics.Record(error);
        public Task<bool> ConfirmRestartAsync() => DialogService.ConfirmAsync(owner, Language.update_title, Language.update_restart_prompt);
        public Task RestartAsync(Action schedule) => owner.RestartForUpdateAsync(schedule);
    }

    private static async Task CheckAsync(MainWindow owner, MainWindowViewModel model, bool manual)
    {
        if (!owner.IsVisible) return;
        using var lifetime = new CancellationTokenSource();
        void Cancel(object? sender, EventArgs e) => lifetime.Cancel();
        owner.Closed += Cancel;
        try
        {
            string rid = RuntimeInformation.RuntimeIdentifier;
            await RunUpdateAsync(new UpdateHost(owner, model, rid), model.Preferences, rid, manual, lifetime.Token);
        }
        catch (Exception error)
        {
            DesktopDiagnostics.Record(error);
            if (manual && owner.IsVisible) owner.ShowUpdateNotice(Language.update_check_failed);
        }
        finally { owner.Closed -= Cancel; }
    }

    internal static async Task RunUpdateAsync(IUpdateHost host, EditorPreferences preferences, string rid,
        bool manual, CancellationToken cancellation)
    {
        if (!manual && preferences.UpdateMode == UpdateMode.Disabled) return;
        try { await UpdateLock.WaitAsync(cancellation); }
        catch (OperationCanceledException) { return; }
        try
        {
            var mode = preferences.UpdateMode;
            var tier = preferences.UpdateChannel;
            bool Current() => !cancellation.IsCancellationRequested && preferences.UpdateChannel == tier &&
                (manual || preferences.UpdateMode == mode);
            var installed = host.InstalledPackage;
            var action = ActionFor(manual, installed != null, mode);
            if (action == UpdateAction.None) return;
            if (action == UpdateAction.ReleasePage) { host.OpenReleasePage(); return; }
            if (!Compatible(installed, rid))
            {
                if (manual) host.Notify(Language.update_check_failed);
                return;
            }

            if (manual) host.Notify(Language.update_checking);
            var channels = Channels(Enum.IsDefined(tier) ? tier : UpdateChannel.Stable, rid);
            UpdateOffer? best = null;
            bool failed = false;
            for (int i = 0; i < channels.Length; i++)
            {
                if (!Current()) return;
                try
                {
                    var offer = await host.CheckAsync(channels[i], i > 0);
                    if (offer == null) continue;
                    if (!Compatible(offer.Package, rid)) { failed = true; continue; }
                    // Compare the installed package's full SemVer, including the prerelease label.
                    if (host.InstalledVersion is { } current && offer.Version <= current) continue;
                    if (best == null || offer.Version > best.Version) best = offer;
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { return; }
                catch (Exception error) { failed = true; host.Record(error); }
            }
            if (!Current()) return;
            if (best == null)
            {
                if (!failed) host.SetBadge(false);
                if (manual) host.Notify(failed ? Language.update_check_failed : Language.update_up_to_date);
                return;
            }
            if (action == UpdateAction.Notify)
            {
                host.SetBadge(true);
                host.Notify(Language.update_available_notify);
                return;
            }

            await best.DownloadAsync(cancellation);
            if (!Current()) return;
            host.SetBadge(true);
            if (action == UpdateAction.Download || !host.CanRestart) { host.Notify(Language.update_downloaded_toast); return; }
            if (await host.ConfirmRestartAsync() && Current() && host.CanRestart)
                await host.RestartAsync(best.ScheduleRestart);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error)
        {
            host.Record(error);
            if (manual && !cancellation.IsCancellationRequested) host.Notify(Language.update_check_failed);
        }
        finally { UpdateLock.Release(); }
    }
}
