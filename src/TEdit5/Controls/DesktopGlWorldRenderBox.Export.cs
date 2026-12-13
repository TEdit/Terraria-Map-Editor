using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using TEdit.Export;
using TEdit.Geometry;
using TEdit.Png;
using TEdit.Properties;
using TEdit5.Controls.WorldRenderEngine;
using TEdit5.Services;
using TEdit5.ViewModels;

namespace TEdit5.Controls;

public sealed partial class DesktopGlWorldRenderBox
{
    // The shared exporters write files on a worker. Only the GL callback may
    // allocate targets or draw. Each export has at most one outstanding chunk.
    private sealed record Chunk(int X, int Y, int Width, int Height, int Scale, TaskCompletionSource<Color[]> Completion, bool Capture);
    private Chunk? _exportChunk;
    private CancellationTokenSource? _export;

    private sealed class ExportProgress(IProgress<ProgressChangedEventArgs>? target, CancellationToken token,
        string title) : IProgress<ProgressChangedEventArgs>
    {
        public void Report(ProgressChangedEventArgs value)
        {
            token.ThrowIfCancellationRequested();
            target?.Report(new ProgressChangedEventArgs(value.ProgressPercentage, title));
        }
    }

    private void CancelExport()
    {
        _export?.Cancel();
        _exportChunk?.Completion.TrySetCanceled();
        _exportChunk = null;
    }

    private async Task ExportSelection(string filename, int scale, IProgress<ProgressChangedEventArgs>? progress)
    {
        if (_document is not { } doc || !doc.Selection.IsActive) return;
        var area = doc.Selection.SelectionArea;
        if (area.Width <= 0 || area.Height <= 0) return;
        if (scale is not (1 or 4 or 8 or 16)) throw new ArgumentOutOfRangeException(nameof(scale));
        if (_export != null) throw new InvalidOperationException();
        using var source = CancellationTokenSource.CreateLinkedTokenSource(doc.ExportCancellation);
        _export = source;
        var token = source.Token;
        var report = new ExportProgress(progress, token, Language.menu_edit_export_selection);
        var layers = doc.Layers;
        try
        {
            token.ThrowIfCancellationRequested();
            if (scale == 1)
                await PngExporter.ExportPixelMapAsync(filename, area, doc.World, ClearColor,
                    layers.ShowWalls, layers.ShowTiles, layers.ShowLiquid, layers.ShowRedWires,
                    layers.ShowBlueWires, layers.ShowGreenWires, layers.ShowYellowWires, report);
            else
                await Task.Run(() => PngExporter.ExportTexturedAsync(filename, area, scale, ClearColor,
                    (x, y, w, h, s) => RequestChunk(x, y, w, h, s, token).GetAwaiter().GetResult(), report), token);
        }
        finally { _export = null; }
    }

    private async Task<bool> ExportTiles(string directory, RectangleInt32 area, IProgress<ProgressChangedEventArgs>? progress)
    {
        if (_document is not { } doc || _export != null || area.Width <= 0 || area.Height <= 0) return false;
        using var source = CancellationTokenSource.CreateLinkedTokenSource(doc.ExportCancellation);
        _export = source;
        var token = source.Token;
        var layers = doc.Layers;
        var state = new LeafletTileExporter.PixelMapState(doc.World, ClearColor, layers.ShowWalls, layers.ShowTiles,
            layers.ShowLiquid, layers.ShowRedWires, layers.ShowBlueWires, layers.ShowGreenWires, layers.ShowYellowWires);
        var report = new ExportProgress(progress, token, Language.menu_edit_export_map_tiles);
        try
        {
            token.ThrowIfCancellationRequested();
            await Task.Run(() => LeafletTileExporter.ExportAsync(directory, area, doc.World.Title, state,
                (dir, region, size, zoom, scale, _, done, total) =>
                    WriteTiles(dir, region, size, zoom, scale, progress, done, total, token),
                report, cancellationToken: token), token);
            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            progress?.Report(new ProgressChangedEventArgs(0, Language.export_tiles_cancelled));
            return false;
        }
        finally { _export = null; }
    }

    private async Task<int> WriteTiles(string directory, RectangleInt32 area, int size, int zoom, int scale,
        IProgress<ProgressChangedEventArgs>? progress, int done, int total, CancellationToken token)
    {
        string folder = Path.Combine(directory, "tiles", zoom.ToString());
        Directory.CreateDirectory(folder);
        int rowSize = size * 4 + 1;
        var data = new byte[size * rowSize];
        int width = area.Width * scale, height = area.Height * scale;
        // Group up to 64 tiles per GPU round trip, then encode on this worker.
        int block = size * 8;
        for (int y = 0; y < height; y += block)
        for (int x = 0; x < width; x += block)
        {
            int w = Math.Min(block, width - x), h = Math.Min(block, height - y);
            var pixels = await RequestChunk(area.Left + x / scale, area.Top + y / scale, w, h, scale, token);
            for (int j = 0; j < h; j += size)
            for (int i = 0; i < w; i += size)
            {
                token.ThrowIfCancellationRequested();
                Array.Clear(data);
                for (int row = 0; row < Math.Min(size, h - j); row++)
                    MemoryMarshal.AsBytes(pixels.AsSpan((row + j) * w + i, Math.Min(size, w - i)))
                        .CopyTo(data.AsSpan(1 + row * rowSize));
                PngWriter.WriteFilteredRgba(Path.Combine(folder, $"{(x + i) / size}_{(y + j) / size}.png"), size, size, data);
                if (++done % 10 == 0 || done == total)
                    progress?.Report(new ProgressChangedEventArgs(done * 99 / total,
                        string.Format(Language.export_tiles_progress, zoom, done, total)));
            }
        }
        return done;
    }

    private async Task<byte[]?> CaptureMapRegionAsync(RectangleInt32 area, int scale, CancellationToken token)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (_document is not { } doc || _export != null || _batch == null || scale is < 1 or > 32 ||
            area.X < 0 || area.Y < 0 || area.Width <= 0 || area.Height <= 0 ||
            area.Width > 1024 / scale || area.Height > 1024 / scale ||
            area.Right > doc.World.TilesWide || area.Bottom > doc.World.TilesHigh) return null;
        using var source = CancellationTokenSource.CreateLinkedTokenSource(token);
        _export = source;
        try
        {
            int width = area.Width * scale, height = area.Height * scale;
            var data = await RequestChunk(area.X, area.Y, width, height, scale, source.Token, true);
            return await Task.Run(() =>
            {
                int stride = width * 4 + 1;
                var buffer = new byte[height * stride];
                for (int y = 0; y < height; y++)
                    MemoryMarshal.AsBytes(data.AsSpan(y * width, width)).CopyTo(buffer.AsSpan(1 + y * stride));
                using var png = new MemoryStream();
                PngWriter.WriteFilteredRgba(png, width, height, buffer);
                return png.ToArray();
            }, source.Token);
        }
        finally { _export = null; }
    }

    private async Task<Color[]> RequestChunk(int x, int y, int width, int height, int scale, CancellationToken token, bool capture = false)
    {
        token.ThrowIfCancellationRequested();
        var result = new TaskCompletionSource<Color[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancellation = token.Register(() => result.TrySetCanceled(token));
        Dispatcher.UIThread.Post(() =>
        {
            if (result.Task.IsCompleted) return;
            if (_document == null || !IsEffectivelyVisible)
            {
                result.TrySetCanceled();
                return;
            }
            _exportChunk = new Chunk(x, y, width, height, scale, result, capture);
            RequestNextFrameRendering();
        });
        return await result.Task.ConfigureAwait(false);
    }

    private void RenderExportChunk(GraphicsDevice device, DocumentViewModel doc)
    {
        var chunk = _exportChunk!;
        _exportChunk = null;
        if (chunk.Completion.Task.IsCompleted) return;
        try
        {
            using var target = new RenderTarget2D(device, chunk.Width, chunk.Height, false, SurfaceFormat.Color,
                DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
            device.SetRenderTarget(target);
            try
            {
                device.Clear(ClearColor);
                bool textureZoom = doc.Layers.ShowTextures && chunk.Scale > doc.Layers.TextureVisibilityZoomLevel;
                if (AppTextures.IsAvailable && (!chunk.Capture || textureZoom))
                    _layers!.DrawExport(chunk.X, chunk.Y, chunk.Scale);
                else
                {
                    using var map = new WorldPixelChunks(device, doc, allowFilter: false);
                    // Match the live viewport and WindowsDX capture. Map colors such as water
                    // have partial alpha and must be composited over the cleared target.
                    _batch!.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                        DepthStencilState.None, RasterizerState.CullNone);
                    map.Draw(_batch, chunk.X, chunk.Y, chunk.Scale, false);
                    _batch.End();
                }
                if (chunk.Capture)
                {
                    _batch!.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                        DepthStencilState.None, RasterizerState.CullNone);
                    _layers!.DrawOverlays(chunk.X, chunk.Y, chunk.Scale, capture: true);
                    WorldOverlays.Draw(doc, _batch, _textures!, chunk.X, chunk.Y, chunk.Scale, false, capture: true);
                    _batch.End();
                }
            }
            finally { device.SetRenderTarget(null); }
            var pixels = new Color[chunk.Width * chunk.Height];
            target.GetData(pixels);
            chunk.Completion.TrySetResult(pixels);
        }
        catch (Exception error) { chunk.Completion.TrySetException(error); }
    }
}
