using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using TEdit.Configuration;
using TEdit.ViewModel;
using TEdit5.Services;

namespace TEdit5.Views;

public partial class MainWindow
{
    internal void RestorePlacement(EditorPreferences preferences)
    {
        var mode = preferences.WindowLaunchMode;
        var saved = mode == WindowLaunchMode.RememberLastPosition ? preferences.MainWindowBounds : null;
        var screen = saved != null ? Screens.ScreenFromPoint(new PixelPoint(saved.Left, saved.Top)) : null;
        bool positionKnown = screen != null;
        screen ??= Screens.Primary;
        if (screen != null)
        {
            var area = screen.WorkingArea;
            double scale = screen.Scaling;
            Width = Math.Max(MinWidth, Math.Min(saved?.Width ?? Width, area.Width / scale - 16));
            Height = Math.Max(MinHeight, Math.Min(saved?.Height ?? Height, area.Height / scale - 48));
            if (positionKnown && saved != null)
            {
                int right = area.Right - (int)Math.Ceiling(Width * scale);
                int bottom = area.Bottom - (int)Math.Ceiling(Height * scale);
                Position = new PixelPoint(Math.Clamp(saved.Left, area.X, Math.Max(area.X, right)),
                    Math.Clamp(saved.Top, area.Y, Math.Max(area.Y, bottom)));
            }
        }

        if (!positionKnown && mode != WindowLaunchMode.Default)
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (mode == WindowLaunchMode.Maximized || saved?.IsMaximized == true)
            WindowState = WindowState.Maximized;

        void Remember()
        {
            if (preferences.WindowLaunchMode != WindowLaunchMode.RememberLastPosition || !IsVisible) return;
            if (WindowState == WindowState.Normal && Bounds.Width >= MinWidth && Bounds.Height >= MinHeight)
                preferences.MainWindowBounds = new WindowBounds(Position.X, Position.Y,
                    (int)Math.Round(Bounds.Width), (int)Math.Round(Bounds.Height));
            else if (WindowState == WindowState.Maximized && preferences.MainWindowBounds is { } last)
                preferences.MainWindowBounds = last with { IsMaximized = true };
        }
        Opened += (_, _) => Remember();
        PositionChanged += (_, _) => Remember();
        SizeChanged += (_, _) => Remember();
        Closing += (_, _) => Remember();
        ApplyBackdrop();
    }

    private void ApplyBackdrop()
    {
        if (!OperatingSystem.IsWindows()) return;
        bool mica = Model.Preferences.EnableMica;
        TransparencyLevelHint = mica ? [WindowTransparencyLevel.Mica, WindowTransparencyLevel.None] : [WindowTransparencyLevel.None];
        Background = Brush.Parse(mica ? "#C02D2D2D" : "#2D2D2D");
    }
}
