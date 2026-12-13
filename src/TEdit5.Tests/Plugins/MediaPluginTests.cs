using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using SkiaSharp;
using TEdit.Editor.Clipboard;
using TEdit.Editor.Plugins;
using TEdit.Terraria;
using TEdit5.Editor;
using TEdit5.Services;
using TEdit5.Services.Plugins;
using TEdit5.ViewModels;
using TEdit5.ViewModels.WorldPanels;
using TEdit5.Views.Plugins;

namespace TEdit5.Tests.Plugins;

public sealed class MediaPluginTests
{
    private static MainWindowViewModel Shell() =>
        new(new DocumentService(), new ToolSelectionViewModel([new ArrowTool(), new SelectTool(), new PencilTool()]));

    private static readonly MapMaterial Red = new(false, 1, 0, 2, SKColors.Red, true);
    private static readonly MapMaterial Blue = new(true, 3, 0, 5, SKColors.Blue, true);

    [AvaloniaFact]
    public void PaletteAndSamplerRespectVisibilityAndTransparentPixels()
    {
        var all = MapMaterial.Read(Path.Combine(AppContext.BaseDirectory, "MapColors.xml"));
        Assert.Contains(all, item => item.Wall);
        Assert.Contains(all, item => !item.Wall && item.Id == 0 && item.Color == SKColor.Parse("#FF976B4B"));
        var platform = new MapMaterial(false, (ushort)TileType.Platform, 1, 0, SKColors.White, true);
        var palette = MapMaterial.Filter([Red, Blue, platform, Red, Blue with { Safe = false }], true, true, true, true);
        Assert.Equal(new[] { Red, Blue }, palette);
        using var source = new SKBitmap(2, 1) { Pixels = [SKColors.Red, SKColors.Transparent] };
        foreach (var mode in Enum.GetValues<PixelSampling>())
        {
            var options = new PixelArtOptions(1, mode);
            using var result = options.Convert(source, palette, default);
            Assert.Equal(SKColors.Red, result.Image.GetPixel(0, 0));
            Assert.Null(result.Schematic);
        }
        var normal = new PixelArtOptions(1);
        using var transparent = normal.Convert(source, palette, default);
        Assert.Equal(1, transparent.Blocks);
        using var backdrop = (normal with { Backdrop = true }).Convert(source, palette, default);
        Assert.Equal(2, backdrop.Blocks);
        Assert.Throws<OperationCanceledException>(() => normal.Convert(source, palette, new(true)));
    }

    [AvaloniaTheory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    public void NonSquareRotationKeepsImageAndSchematicInSync(int turns, bool mirror)
    {
        using var source = new SKBitmap(3, 2) { Pixels = [SKColors.Red, SKColors.Blue, default, SKColors.Blue, default, SKColors.Red] };
        var options = new PixelArtOptions(1, QuarterTurns: turns, Mirror: mirror, GenerateSchematic: true);
        using var result = options.Convert(source, [Red, Blue], default);
        Assert.Equal(turns % 2 == 0 ? 3 : 2, result.Width);
        Assert.Equal(4, result.Blocks);
        Assert.Equal(result.Width + 1, result.Schematic!.Size.X);
        Assert.Equal(result.Height + 1, result.Schematic.Size.Y);
        for (int x = 0; x < result.Width; x++)
        for (int y = 0; y < result.Height; y++)
        {
            var tile = result.Schematic.Tiles[x, y];
            var pixel = result.Image.GetPixel(x, y);
            Assert.Equal(pixel == SKColors.Red, tile.IsActive);
            Assert.Equal(pixel == SKColors.Red ? 2 : 0, tile.TileColor);
            Assert.Equal(pixel == SKColors.Blue ? 3 : 0, tile.Wall);
            Assert.Equal(pixel == SKColors.Blue ? 5 : 0, tile.WallColor);
        }
    }

    [AvaloniaFact]
    public void OutputFilesRoundTripAndGridIsImageOnly()
    {
        using var source = new SKBitmap(3, 2);
        source.Erase(SKColors.Red);
        var options = new PixelArtOptions(2, Grid: SKColors.Lime, OffsetX: 1, OffsetY: 1, GenerateSchematic: true);
        using var result = options.Convert(source, [Red], default);
        Assert.Equal(2, result.Blocks);
        Assert.Equal(SKColors.Lime, result.Image.GetPixel(1, 1));
        Assert.Equal(SKColors.Red, result.Image.GetPixel(0, 0));
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            foreach (string extension in new[] { ".png", ".jpg", ".bmp" })
            {
                string path = Path.Combine(folder.FullName, "image" + extension);
                result.SaveImage(path);
                using var image = SKBitmap.Decode(path);
                Assert.Equal(3, image.Width);
                Assert.Equal(2, image.Height);
                if (extension != ".jpg") Assert.Equal(SKColors.Red, image.GetPixel(0, 0));
            }
            string schematic = Path.Combine(folder.FullName, "test.TEditSch");
            result.Schematic!.Save(schematic, WorldConfiguration.CompatibleVersion);
            var saved = ClipboardBuffer.Load(schematic);
            Assert.Equal(1, saved.Tiles[1, 0].Type);
            Assert.Equal(2, saved.Tiles[1, 0].TileColor);
        }
        finally { folder.Delete(true); }
    }

    [AvaloniaFact]
    public async Task RapidEditUndoRedoProducesWpfReplayAndSeeksInBothDirections()
    {
        using var model = Shell();
        var builder = new NewWorldViewModel();
        builder.Draft.TilesWide = 200;
        builder.Draft.TilesHigh = 450;
        builder.Draft.GroundLevel = 100;
        builder.Draft.RockLevel = 190;
        var world = await builder.CreateAsync(null, CancellationToken.None);
        var doc = new DocumentViewModel(world, model.ToolSelection, model.ToolSelection.TilePicker);
        model.ReplaceDocument(doc);
        world.Tiles[1, 1] = default;
        using var capture = new ReplayCapture(doc.UndoManager, world);
        doc.UndoManager.SaveTile(1, 1);
        world.Tiles[1, 1] = new Tile { Type = 1, IsActive = true };
        doc.UndoManager.SaveUndo();
        doc.NavigateHistory(0);
        doc.NavigateHistory(1);
        var recording = await capture.FinishAsync();
        Assert.Equal(3, recording.Frames.Count);
        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.TEditReplay");
        try
        {
            var saved = world.LastSave;
            var revision = world.FileRevision;
            ReplayCapture.Save(recording, path);
            Assert.Equal(saved, world.LastSave);
            Assert.Equal(revision, world.FileRevision);
            var wpf = new ReplayFile();
            wpf.Load(path);
            Assert.Equal(3, wpf.Frames.Count);
            Assert.True(wpf.BaselineWorld.Tiles[1, 1].IsActive);
            var (target, player, regions) = ReplayCapture.Open(path);
            Assert.All(regions, area => Assert.Equal(new TEdit.Geometry.RectangleInt32(1, 1, 1, 1), area));
            Assert.False(target.Tiles[1, 1].IsActive);
            player.StepForward();
            Assert.True(target.Tiles[1, 1].IsActive);
            player.StepForward();
            Assert.False(target.Tiles[1, 1].IsActive);
            player.SeekByTime(player.TotalTime);
            Assert.True(target.Tiles[1, 1].IsActive);
            player.StepBackward();
            Assert.False(target.Tiles[1, 1].IsActive);
            player.Seek(0);
            Assert.False(target.Tiles[1, 1].IsActive);
            File.WriteAllBytes(path, "TERP"u8.ToArray());
            Assert.Throws<EndOfStreamException>(() => ReplayCapture.Open(path));
        }
        finally { File.Delete(path); }
    }

    [AvaloniaFact]
    public async Task CompactMediaWindowsKeepControlsReachableAndCloseWithSession()
    {
        using var model = Shell();
        var world = new World(450, 200, "test") { Tiles = new Tile[200, 450] };
        var doc = new DocumentViewModel(world, model.ToolSelection, model.ToolSelection.TilePicker);
        model.ReplaceDocument(doc);
        var art = new PixelArtWindow(model) { Width = 530, Height = 360 };
        var recorder = new ReplayRecorderWindow(model, doc, () => Task.FromResult(false));
        var player = new ReplayPlayerWindow(model, doc, new ReplayPlayer(new() { BaselineWorld = world }), []) { Width = 300 };
        try
        {
            art.Show();
            recorder.Show();
            player.Show();
            var input = art.GetVisualDescendants().OfType<Image>().First(i => i.Parent is Grid);
            for (int i = 0; i < 100 && input.Source == null; i++) await Task.Delay(20);
            Assert.NotNull(input.Source);
            art.UpdateLayout();
            var scroll = art.GetVisualDescendants().OfType<ScrollViewer>().First();
            Assert.True(scroll.Extent.Height > scroll.Viewport.Height);
            Assert.True(scroll.Extent.Width <= scroll.Viewport.Width + 1);
            foreach (var window in new Window[] { player, recorder })
            {
                window.UpdateLayout();
                foreach (var button in window.GetVisualDescendants().OfType<Button>().Where(b => b.Parent is WrapPanel))
                {
                    var location = button.TranslatePoint(default, window)!.Value;
                    Assert.InRange(location.X + button.Bounds.Width, 0, window.ClientSize.Width);
                    Assert.InRange(location.Y + button.Bounds.Height, 0, window.ClientSize.Height);
                }
            }
            model.SelectedDocument = null;
            Assert.False(recorder.IsVisible);
            Assert.False(player.IsVisible);
        }
        finally { art.Close(); recorder.Close(); player.Close(); }
    }
}
