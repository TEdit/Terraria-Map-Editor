using System;
using System.IO;
using System.Threading.Tasks;
using Android.App;
using Android.Runtime;
using Android.Util;
using Avalonia;
using Avalonia.Android;
using Avalonia.Threading;
using ReactiveUI.Avalonia;
using Rikka.Shizuku;
using TEdit5.Services;

namespace TEdit5.Android;

[Application(Label = "TEdit", Icon = "@drawable/icon", LargeHeap = true)]
public class AndroidApplication : AvaloniaAndroidApplication<App>
{
    private const string BundledPackResourceName = "TEdit5.Android.Vanilla.tpack";
    private const string BundledMapColorsResourceName = "TEdit5.Android.MapColors.xml";

    protected AndroidApplication(IntPtr javaReference, JniHandleOwnership transfer)
        : base(javaReference, transfer)
    {
    }

    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        ShizukuProvider.EnableMultiProcessSupport(false);
        var host = new AndroidPlatformHost(this);
        PlatformHost.Current = host;
        host.ScheduleStartupCleanup();

        return base.CustomizeAppBuilder(builder)
            .WithInterFont()
            .UseReactiveUI(_ => { })
            .AfterSetup(_ => StartBundledTexturesAsync());
    }

    private void StartBundledTexturesAsync()
    {
        EnsureBundledMapColorsExtracted();
        if (IsBundledTexturePackCurrent())
        {
            AppTextures.Start();
            return;
        }

        _ = Task.Run(() =>
        {
            EnsureBundledTexturePackExtracted();
            Dispatcher.UIThread.Post(() =>
            {
                try { AppTextures.Start(); }
                catch (Exception ex) { Log.Warn("TEditTextures", $"Failed to start AppTextures: {ex.Message}"); }
            });
        });
    }

    private static string ComputeTextureStamp()
    {
        string ver = typeof(AndroidApplication).Assembly.GetName().Version?.ToString() ?? "1";
        try
        {
            #pragma warning disable CA1422
            var context = global::Android.App.Application.Context;
            var info = context.PackageManager?.GetPackageInfo(context.PackageName!, 0);
            #pragma warning restore CA1422
            if (!string.IsNullOrEmpty(info?.VersionName))
                ver = info!.VersionName!;
        }
        catch { }

        using var stream = typeof(AndroidApplication).Assembly.GetManifestResourceStream(BundledPackResourceName);
        long len = stream?.Length ?? 0;
        return $"{ver}:{len}";
    }

    private static bool IsBundledTexturePackCurrent()
    {
        try
        {
            var contentDir = Path.Combine(AppContext.BaseDirectory, "Content");
            var destPath = Path.Combine(contentDir, "Vanilla.tpack");
            var stampPath = destPath + ".stamp";
            if (!File.Exists(destPath) || !File.Exists(stampPath)) return false;
            return string.Equals(File.ReadAllText(stampPath).Trim(), ComputeTextureStamp(), StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    private static void EnsureBundledTexturePackExtracted()
    {
        try
        {
            var contentDir = Path.Combine(AppContext.BaseDirectory, "Content");
            var destPath = Path.Combine(contentDir, "Vanilla.tpack");
            var stampPath = destPath + ".stamp";
            var stamp = ComputeTextureStamp();

            if (File.Exists(destPath) && File.Exists(stampPath) &&
                string.Equals(File.ReadAllText(stampPath).Trim(), stamp, StringComparison.Ordinal))
                return;

            Directory.CreateDirectory(contentDir);
            using var input = typeof(AndroidApplication).Assembly.GetManifestResourceStream(BundledPackResourceName);
            if (input == null) return;

            var tmpPath = destPath + ".tmp";
            using (var output = File.Create(tmpPath))
                input.CopyTo(output);

            File.Move(tmpPath, destPath, overwrite: true);
            File.WriteAllText(stampPath, stamp);
        }
        catch (Exception ex)
        {
            Log.Warn("TEditTextures", $"Failed to extract bundled Vanilla.tpack: {ex.Message}");
        }
    }

    private static void EnsureBundledMapColorsExtracted()
    {
        try
        {
            var destPath = Path.Combine(AppContext.BaseDirectory, "MapColors.xml");
            using var input = typeof(AndroidApplication).Assembly.GetManifestResourceStream(BundledMapColorsResourceName);
            if (input == null) return;
            if (File.Exists(destPath) && new FileInfo(destPath).Length == input.Length)
                return;

            var tmpPath = destPath + ".tmp";
            using (var output = File.Create(tmpPath))
                input.CopyTo(output);

            File.Move(tmpPath, destPath, overwrite: true);
        }
        catch (Exception ex)
        {
            Log.Warn("TEdit", $"Failed to extract bundled MapColors.xml: {ex.Message}");
        }
    }
}
