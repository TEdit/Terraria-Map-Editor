using TUnit.Assertions.Enums;
using Avalonia;
using Avalonia.Controls;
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

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task PaletteAndSamplerRespectVisibilityAndTransparentPixels()
    {
        var all = MapMaterial.Read(Path.Combine(AppContext.BaseDirectory, "MapColors.xml"));
        await Assert.That(all).Contains(item => item.Wall);
        await Assert.That(all).Contains(item => !item.Wall && item.Id == 0 && item.Color == SKColor.Parse("#FF976B4B"));
        var platform = new MapMaterial(false, (ushort)TileType.Platform, 1, 0, SKColors.White, true);
        var palette = MapMaterial.Filter([Red, Blue, platform, Red, Blue with { Safe = false }], true, true, true, true);
        await Assert.That(palette).IsEquivalentTo(new[] { Red, Blue }, CollectionOrdering.Matching);
        using var source = new SKBitmap(2, 1) { Pixels = [SKColors.Red, SKColors.Transparent] };
        foreach (var mode in Enum.GetValues<PixelSampling>())
        {
            var options = new PixelArtOptions(1, mode);
            using var result = options.Convert(source, palette, default);
            await Assert.That(result.Image.GetPixel(0, 0)).IsEqualTo(SKColors.Red);
            await Assert.That(result.Schematic).IsNull();
        }
        var normal = new PixelArtOptions(1);
        using var transparent = normal.Convert(source, palette, default);
        await Assert.That(transparent.Blocks).IsEqualTo(1);
        using var backdrop = (normal with { Backdrop = true }).Convert(source, palette, default);
        await Assert.That(backdrop.Blocks).IsEqualTo(2);
        await Assert.That(() => normal.Convert(source, palette, new(true))).ThrowsExactly<OperationCanceledException>();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments(0, false)]
    [Arguments(1, false)]
    [Arguments(2, false)]
    [Arguments(3, false)]
    [Arguments(0, true)]
    [Arguments(1, true)]
    [Arguments(2, true)]
    [Arguments(3, true)]
    public async Task NonSquareRotationKeepsImageAndSchematicInSync(int turns, bool mirror)
    {
        using var source = new SKBitmap(3, 2) { Pixels = [SKColors.Red, SKColors.Blue, default, SKColors.Blue, default, SKColors.Red] };
        var options = new PixelArtOptions(1, QuarterTurns: turns, Mirror: mirror, GenerateSchematic: true);
        using var result = options.Convert(source, [Red, Blue], default);
        await Assert.That(result.Width).IsEqualTo(turns % 2 == 0 ? 3 : 2);
        await Assert.That(result.Blocks).IsEqualTo(4);
        await Assert.That(result.Schematic!.Size.X).IsEqualTo(result.Width + 1);
        await Assert.That(result.Schematic.Size.Y).IsEqualTo(result.Height + 1);
        for (int x = 0; x < result.Width; x++)
        for (int y = 0; y < result.Height; y++)
        {
            var tile = result.Schematic.Tiles[x, y];
            var pixel = result.Image.GetPixel(x, y);
            await Assert.That(tile.IsActive).IsEqualTo(pixel == SKColors.Red);
            await Assert.That(tile.TileColor).IsEqualTo(pixel == SKColors.Red ? 2 : 0);
            await Assert.That(tile.Wall).IsEqualTo(pixel == SKColors.Blue ? 3 : 0);
            await Assert.That(tile.WallColor).IsEqualTo(pixel == SKColors.Blue ? 5 : 0);
        }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task OutputFilesRoundTripAndGridIsImageOnly()
    {
        using var source = new SKBitmap(3, 2);
        source.Erase(SKColors.Red);
        var options = new PixelArtOptions(2, Grid: SKColors.Lime, OffsetX: 1, OffsetY: 1, GenerateSchematic: true);
        using var result = options.Convert(source, [Red], default);
        await Assert.That(result.Blocks).IsEqualTo(2);
        await Assert.That(result.Image.GetPixel(1, 1)).IsEqualTo(SKColors.Lime);
        await Assert.That(result.Image.GetPixel(0, 0)).IsEqualTo(SKColors.Red);
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            foreach (string extension in new[] { ".png", ".jpg", ".bmp" })
            {
                string path = Path.Combine(folder.FullName, "image" + extension);
                result.SaveImage(path);
                using var image = SKBitmap.Decode(path);
                await Assert.That(image.Width).IsEqualTo(3);
                await Assert.That(image.Height).IsEqualTo(2);
                if (extension != ".jpg") await Assert.That(image.GetPixel(0, 0)).IsEqualTo(SKColors.Red);
            }
            string schematic = Path.Combine(folder.FullName, "test.TEditSch");
            result.Schematic!.Save(schematic, WorldConfiguration.CompatibleVersion);
            var saved = ClipboardBuffer.Load(schematic);
            await Assert.That(saved.Tiles[1, 0].Type).IsEqualTo(1);
            await Assert.That(saved.Tiles[1, 0].TileColor).IsEqualTo(2);
        }
        finally { folder.Delete(true); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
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
        await Assert.That(recording.Frames.Count).IsEqualTo(3);
        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.TEditReplay");
        try
        {
            var saved = world.LastSave;
            var revision = world.FileRevision;
            ReplayCapture.Save(recording, path);
            await Assert.That(world.LastSave).IsEqualTo(saved);
            await Assert.That(world.FileRevision).IsEqualTo(revision);
            var wpf = new ReplayFile();
            wpf.Load(path);
            await Assert.That(wpf.Frames.Count).IsEqualTo(3);
            await Assert.That(wpf.BaselineWorld.Tiles[1, 1].IsActive).IsTrue();
            var (target, player, regions) = ReplayCapture.Open(path);
            foreach (var area in regions) area.ShouldBe(new TEdit.Geometry.RectangleInt32(1, 1, 1, 1));
            await Assert.That(target.Tiles[1, 1].IsActive).IsFalse();
            player.StepForward();
            await Assert.That(target.Tiles[1, 1].IsActive).IsTrue();
            player.StepForward();
            await Assert.That(target.Tiles[1, 1].IsActive).IsFalse();
            player.SeekByTime(player.TotalTime);
            await Assert.That(target.Tiles[1, 1].IsActive).IsTrue();
            player.StepBackward();
            await Assert.That(target.Tiles[1, 1].IsActive).IsFalse();
            player.Seek(0);
            await Assert.That(target.Tiles[1, 1].IsActive).IsFalse();
            File.WriteAllBytes(path, "TERP"u8.ToArray());
            await Assert.That(() => ReplayCapture.Open(path)).ThrowsExactly<EndOfStreamException>();
        }
        finally { File.Delete(path); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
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
            await Assert.That(input.Source).IsNotNull();
            art.UpdateLayout();
            var scroll = art.GetVisualDescendants().OfType<ScrollViewer>().First();
            await Assert.That(scroll.Extent.Height > scroll.Viewport.Height).IsTrue();
            await Assert.That(scroll.Extent.Width <= scroll.Viewport.Width + 1).IsTrue();
            foreach (var window in new Window[] { player, recorder })
            {
                window.UpdateLayout();
                foreach (var button in window.GetVisualDescendants().OfType<Button>().Where(b => b.Parent is WrapPanel))
                {
                    var location = button.TranslatePoint(default, window)!.Value;
                    await Assert.That(location.X + button.Bounds.Width).IsBetween(0, window.ClientSize.Width);
                    await Assert.That(location.Y + button.Bounds.Height).IsBetween(0, window.ClientSize.Height);
                }
            }
            model.SelectedDocument = null;
            await Assert.That(recorder.IsVisible).IsFalse();
            await Assert.That(player.IsVisible).IsFalse();
        }
        finally { art.Close(); recorder.Close(); player.Close(); }
    }
}
