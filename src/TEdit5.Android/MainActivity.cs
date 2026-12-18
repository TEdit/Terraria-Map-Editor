using Android.App;
using Android.Content.PM;
using Android.Content.Res;
using Android.OS;
using Android.Views;
using Android.Widget;
using AndroidX.Core.View;
using Avalonia;
using Avalonia.Android;
using Avalonia.Threading;
using TEdit.Properties;
using TEdit5.Platform;
using AndroidColor = Android.Graphics.Color;

namespace TEdit5.Android;

[Activity(
    Label = "TEdit",
    Theme = "@style/TEditMobileTheme",
    Icon = "@drawable/icon",
    MainLauncher = true,
    LaunchMode = LaunchMode.SingleTop,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode |
                           ConfigChanges.KeyboardHidden | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize)]
public class MainActivity : AvaloniaMainActivity
{
    private long _lastBackPressMs;
    private bool _exitPromptOpen;
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        if (Window != null)
        {
            // Support modern edge-to-edge (Android 15+ / HyperOS) cleanly with dark system bars
            // and explicit DisplayCutout + SystemBars safe-area insets.
            WindowCompat.SetDecorFitsSystemWindows(Window, false);

            if (OperatingSystem.IsAndroidVersionAtLeast(28) && Window.Attributes != null)
            {
                Window.Attributes.LayoutInDisplayCutoutMode = LayoutInDisplayCutoutMode.ShortEdges;
            }

            #pragma warning disable CA1422
            Window.SetStatusBarColor(AndroidColor.ParseColor("#181A20"));
            Window.SetNavigationBarColor(AndroidColor.ParseColor("#181A20"));
            #pragma warning restore CA1422

            var controller = WindowCompat.GetInsetsController(Window, Window.DecorView);
            if (controller != null)
            {
                controller.AppearanceLightStatusBars = false;
                controller.AppearanceLightNavigationBars = false;
            }

            var contentView = FindViewById(global::Android.Resource.Id.Content) ?? Window.DecorView;
            ViewCompat.SetOnApplyWindowInsetsListener(contentView, new SafeAreaInsetsListener(this));
            ViewCompat.RequestApplyInsets(contentView);
        }
    }

    public override void OnConfigurationChanged(Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        RequestSafeAreaRefresh();
    }

    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        if (hasFocus) RequestSafeAreaRefresh();
    }

    protected override void OnPause()
    {
        base.OnPause();
        AndroidPlatformHost.OnAppPaused();
    }

    private void RequestSafeAreaRefresh()
    {
        var contentView = FindViewById(global::Android.Resource.Id.Content) ?? Window?.DecorView;
        if (contentView != null)
            ViewCompat.RequestApplyInsets(contentView);
    }

    private sealed class SafeAreaInsetsListener(MainActivity activity)
        : Java.Lang.Object, IOnApplyWindowInsetsListener
    {
        public WindowInsetsCompat? OnApplyWindowInsets(View? v, WindowInsetsCompat? insets)
        {
            if (insets == null) return WindowInsetsCompat.Consumed;
            var bars = insets.GetInsets(
                WindowInsetsCompat.Type.SystemBars() |
                WindowInsetsCompat.Type.DisplayCutout() |
                WindowInsetsCompat.Type.Ime());
            if (bars == null) return WindowInsetsCompat.Consumed;
            float density = activity.Resources?.DisplayMetrics?.Density ?? 1f;
            if (density <= 0f) density = 1f;

            var padding = new Thickness(
                bars.Left / density,
                bars.Top / density,
                bars.Right / density,
                bars.Bottom / density);

            AndroidPlatformHost.UpdateSafeAreaInsets(padding);
            return WindowInsetsCompat.Consumed;
        }
    }

    public override bool DispatchTouchEvent(MotionEvent? e)
    {
        if (e != null && NeedsToolTypeNormalization(e))
        {
            var normalized = CloneAsFinger(e);
            if (normalized != null)
            {
                try { return base.DispatchTouchEvent(normalized); }
                finally { normalized.Recycle(); }
            }
        }

        return base.DispatchTouchEvent(e);
    }

    public override bool DispatchKeyEvent(KeyEvent? e)
    {
        if (e is { KeyCode: Keycode.Back, Action: KeyEventActions.Up })
        {
            if (ModalOverlayHost.Current is { HasActiveModal: true } host && host.TryDismissTopModal())
                return true;

            if (AndroidPlatformHost.TryCancelActivePaste())
                return true;

            if (AndroidPlatformHost.HasUnsavedChanges)
            {
                if (!_exitPromptOpen)
                {
                    _exitPromptOpen = true;
                    Dispatcher.UIThread.Post(async () =>
                    {
                        try
                        {
                            if (await AndroidPlatformHost.ConfirmExitAsync())
                            {
                                AndroidPlatformHost.OnCleanExit();
                                Finish();
                            }
                        }
                        catch (Exception ex)
                        {
                            global::Android.Util.Log.Warn("TEditBack", ex.ToString());
                        }
                        finally { _exitPromptOpen = false; }
                    });
                }
                return true;
            }

            long now = SystemClock.UptimeMillis();
            if (now - _lastBackPressMs > 2000)
            {
                _lastBackPressMs = now;
                Toast.MakeText(this, Language.android_press_back_to_exit, ToastLength.Short)?.Show();
                return true;
            }

            AndroidPlatformHost.OnCleanExit();
            Finish();
            return true;
        }
        return base.DispatchKeyEvent(e);
    }

    private static bool NeedsToolTypeNormalization(MotionEvent e)
    {
        int count = e.PointerCount;
        for (int i = 0; i < count; i++)
        {
            if (e.GetToolType(i) == MotionEventToolType.Unknown)
                return true;
        }
        return false;
    }

    private static MotionEvent? CloneAsFinger(MotionEvent e)
    {
        int count = e.PointerCount;
        var props = new MotionEvent.PointerProperties[count];
        var coords = new MotionEvent.PointerCoords[count];

        for (int i = 0; i < count; i++)
        {
            var p = new MotionEvent.PointerProperties();
            e.GetPointerProperties(i, p);
            if (p.ToolType == MotionEventToolType.Unknown)
                p.ToolType = MotionEventToolType.Finger;
            props[i] = p;

            var c = new MotionEvent.PointerCoords();
            e.GetPointerCoords(i, c);
            coords[i] = c;
        }

        return MotionEvent.Obtain(
            e.DownTime,
            e.EventTime,
            e.Action,
            count,
            props,
            coords,
            e.MetaState,
            e.ButtonState,
            e.XPrecision,
            e.YPrecision,
            e.DeviceId,
            e.EdgeFlags,
            e.Source,
            e.Flags);
    }
}
