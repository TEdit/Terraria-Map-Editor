using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TEdit.Terraria;
using TEdit.Terraria.Objects;
using TEdit.Terraria.Player;
using TEdit5.Controls.WorldRenderEngine;
using TEdit5.Services;
using TEdit5.ViewModels.Inspect;
using TEdit5.Views.Inspect;

namespace TEdit5.RenderSpike;

internal static class PreviewChecks
{
    public static void Configure(App app)
    {
        if (app.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
            throw new NotSupportedException("The thumbnail check requires a desktop application.");
        desktop.Startup += (_, _) =>
        {
            var panel = new StackPanel();
            var window = new Window { Content = panel, Width = 320, Height = 320 };
            desktop.MainWindow = window;
            window.Loaded += async (_, _) =>
            {
                try
                {
                    // Let the first window layout and GL initialization finish before timing async work.
                    await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                    await Check(panel);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine(ex);
                    desktop.Shutdown(1);
                    return;
                }
                window.Close();
            };
        };
    }

    private static async Task Check(StackPanel panel)
    {
        if (!SpritePreviews.IsAvailable) throw new InvalidOperationException("No texture source available.");
        var browser = new SpriteBrowser();
        var model = new SpriteBrowserViewModel(new World(32, 32, "Preview"));
        var styles = model.Sheets.Single(s => s.Tile == 242).Styles.Take(16).ToArray();
        if (styles.Length != 16) throw new InvalidOperationException("Expected 16 painting styles.");

        // Compare identical regions using the old synchronous per-row path and the browser's new path.
        using (var warm = SpritePreviews.Load(242, new PixelRect(0, 0, 1, 1)))
            if (warm == null) throw new InvalidOperationException("Could not open painting sheet.");
        var timer = Stopwatch.StartNew();
        foreach (var item in styles)
        {
            var tile = WorldConfiguration.TileProperties[item.Tile];
            var uv = TileProperty.GetRenderUV(item.Tile, item.UV.X, item.UV.Y);
            using var image = SpritePreviews.Load(item.Tile, new PixelRect(uv.X, uv.Y,
                item.SizeTiles.X * item.SizePixelsInterval.X - tile.FrameGap.X,
                item.SizeTiles.Y * item.SizePixelsInterval.Y - tile.FrameGap.Y));
            if (image == null) throw new InvalidOperationException("Missing painting crop.");
        }
        Console.WriteLine($"16 synchronous decodes + crops: {timer.Elapsed.TotalMilliseconds:F2} ms");

        static async Task Show(SpriteItem item)
        {
            using var image = await SpritePreviews.ThumbnailAsync(item, CancellationToken.None);
            if (image == null) throw new InvalidOperationException($"Missing crop {item.Tile}/{item.Style}.");
        }
        timer.Restart();
        var initial = Task.WhenAll(styles.Select(Show));
        var submitted = timer.Elapsed.TotalMilliseconds;
        await initial;
        Console.WriteLine($"First 16 crops: {submitted:F2} ms to queue, {timer.Elapsed.TotalMilliseconds:F2} ms until ready, {SpritePreviews.SheetsDecoded} decode(s).");
        if (SpritePreviews.SheetsDecoded != 1) throw new InvalidOperationException("Expected one shared decode.");
        double[] times = new double[40];
        for (int i = 0; i < times.Length; i++)
        {
            timer.Restart();
            foreach (var item in styles.Reverse()) await Show(item);
            times[i] = timer.Elapsed.TotalMilliseconds;
        }
        Array.Sort(times);
        if (SpritePreviews.SheetsDecoded != 1) throw new InvalidOperationException("Revisit decoded again.");
        Console.WriteLine($"16 revisited crops p50 {times[19]:F3} ms, p95 {times[37]:F3} ms, {SpritePreviews.CachedBytes} cached bytes.");

        // Reuse an actual row while a different sheet is being decoded, then detach.
        var row = new ContentControl { ContentTemplate = browser.ThumbnailTemplate, Content = styles[0] };
        panel.Children.Add(row);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        Image Preview() => row.GetVisualDescendants().OfType<Image>().Single();
        if (Preview().Source == null) throw new InvalidOperationException("Initial thumbnail missing.");
        var chest = model.Sheets.Single(s => s.Tile == 21).Default;
        row.Content = chest;
        row.Content = styles[1];
        await Show(chest);
        var imageRow = Preview();
        if (imageRow.DataContext != styles[1] || imageRow.Source?.Size.Width !=
            styles[1].SizeTiles.X * styles[1].SizePixelsInterval.X - WorldConfiguration.TileProperties[242].FrameGap.X)
            throw new InvalidOperationException("Stale recycled thumbnail.");
        panel.Children.Clear();
        if (imageRow.Source != null) throw new InvalidOperationException("Detached bitmap retained.");
        Console.WriteLine("Recycled row, cancellation and detach checks passed.");

        // A cross-category result page gets no benefit from consecutive styles sharing a sheet.
        int[] ids = [10, 14, 15, 16, 17, 18, 29, 33, 34, 79, 87, 88];
        var mixed = ids.Select(id => model.Sheets.Single(sheet => sheet.Tile == id).Default).ToArray();
        int before = SpritePreviews.SheetsDecoded;
        timer.Restart();
        var loading = Task.WhenAll(mixed.Select(Show));
        var queued = timer.Elapsed.TotalMilliseconds;
        await loading;
        Console.WriteLine($"12 distinct sheets: {queued:F2} ms to queue, {timer.Elapsed.TotalMilliseconds:F2} ms until ready.");
        timer.Restart();
        foreach (var item in mixed.Reverse()) await Show(item);
        Console.WriteLine($"12 mixed revisits: {timer.Elapsed.TotalMilliseconds:F3} ms.");
        if (SpritePreviews.SheetsDecoded != before + mixed.Length)
            throw new InvalidOperationException("Mixed page decoded more than once.");

        using var hair = PlayerPortrait.RenderHair(0);
        using var player = PlayerPortrait.RenderPreview(new PlayerCharacter());
        if (hair?.PixelSize != new PixelSize(80, 112) || player?.PixelSize != new PixelSize(160, 224))
            throw new InvalidOperationException("Missing player portrait or hair.");
        if (WorldPalettes.Sample("Tiles_0", 18) == null || WorldPalettes.Sample("Wall_1", 44) == null)
            throw new InvalidOperationException("Missing realistic map sample.");
        Console.WriteLine("Player portrait, hair and map palette samples passed.");
    }
}
