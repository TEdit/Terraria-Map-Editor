using TEdit.Editor.Edits;
using Avalonia.Controls;
using Avalonia.VisualTree;
using SkiaSharp;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit.Terraria.Objects;
using TEdit5.Editor;
using TEdit5.Services;
using TEdit5.Services.Plugins;
using TEdit5.ViewModels;
using TEdit5.ViewModels.WorldPanels;
using TEdit5.Views.Plugins;

namespace TEdit5.Tests.Plugins;

public sealed class PluginWorkflowTests
{
    private static MainWindowViewModel Shell() =>
        new(new DocumentService(), new ToolSelectionViewModel([new ArrowTool(), new SelectTool(), new PencilTool()]));

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task ReplacingPixelArtImageInvalidatesOutputAndOverwriteTarget()
    {
        using var model = Shell();
        var folder = Directory.CreateTempSubdirectory();
        var art = new PixelArtWindow(model);
        try
        {
            art.Show();
            var input = art.GetVisualDescendants().OfType<Image>().First(i => i.Parent is Grid);
            for (int i = 0; i < 150 && input.Source == null; i++) await Task.Delay(20);
            await Assert.That(input.Source).IsNotNull();
            Button Action(string title) => art.GetVisualDescendants().OfType<Button>()
                .Single(b => b.Content is TextBlock text && text.Text == title);
            var overwrite = Action(Language.plugin_pixelart_overwrite_existing);
            var save = Action(Language.plugin_pixelart_save_schematic);
            var imageSave = Action(Language.plugin_pixelart_save_image);
            var copy = Action(Language.plugin_pixelart_copy_to_clipboard);
            var remove = Action(Language.plugin_pixelart_del_null_colors);
            await Assert.That(ToolTip.GetTip(imageSave)).IsEqualTo(Language.plugin_pixelart_save_image_tooltip);
            var schematic = art.GetVisualDescendants().OfType<CheckBox>()
                .Single(c => c.Content is TextBlock text && text.Text == Language.plugin_pixelart_generate_schematic);
            schematic.IsChecked = true;
            string first = Path.Combine(folder.FullName, "first.png"), second = Path.Combine(folder.FullName, "second.png");
            using var image = new SKBitmap(8, 8);
            image.Erase(SKColors.Red);
            using (var output = File.Create(first)) image.Encode(output, SKEncodedImageFormat.Png, 100);
            image.Erase(SKColors.Blue);
            using (var output = File.Create(second)) image.Encode(output, SKEncodedImageFormat.Png, 100);
            await art.LoadAsync(first);
            await art.ConvertAsync();
            string target = Path.Combine(folder.FullName, "first.TEditSch");
            art.SaveSchematic(target);
            await Assert.That(File.Exists(target)).IsTrue();
            foreach (var b in new[] { save, overwrite, imageSave, copy, remove }) b.IsEnabled.ShouldBeTrue();
            await Assert.That(() => art.LoadAsync(target + ".missing")).ThrowsExactly<FileNotFoundException>();
            await Assert.That(overwrite.IsEnabled).IsTrue();
            await art.LoadAsync(second);
            foreach (var b in new[] { save, overwrite, imageSave, copy, remove }) b.IsEnabled.ShouldBeFalse();
            await Assert.That(art.GetVisualDescendants().OfType<Image>().Last(i => i.Parent is Grid).Source).IsNull();
            await art.ConvertAsync();
            await Assert.That(save.IsEnabled).IsTrue();
            await Assert.That(overwrite.IsEnabled).IsFalse();
            art.GetVisualDescendants().OfType<NumericUpDown>().Single(n => n.Minimum == -200).Value = 2;
            await art.ResizeAsync();
            await Assert.That(save.IsEnabled).IsFalse();
            await Assert.That(input.Source!.Size.Width).IsEqualTo(16d);
        }
        finally { art.Close(); folder.Delete(true); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task RecordingCloseCanCancelOrDiscardWithoutLosingDocumentAccess()
    {
        using var model = Shell();
        var world = new World(450, 200, "test") { Tiles = new Tile[200, 450] };
        var doc = new DocumentViewModel(world, model.ToolSelection, model.ToolSelection.TilePicker);
        model.ReplaceDocument(doc);
        var recorder = new ReplayRecorderWindow(model, doc, () => Task.FromResult(false));
        recorder.Show();
        await recorder.ToggleAsync();
        await Assert.That(recorder.HasRecording).IsTrue();
        var prompt = recorder.ConfirmStopAsync();
        await Assert.That(model.CanEdit).IsFalse();
        await Assert.That(await recorder.ConfirmStopAsync()).IsFalse();
        recorder.OwnedWindows.ShouldHaveSingleItem().Close(2);
        await Assert.That(await prompt).IsFalse();
        await Assert.That(model.CanEdit).IsTrue();
        await Assert.That(recorder.HasRecording).IsTrue();
        recorder.Close();
        for (int i = 0; i < 50 && !recorder.OwnedWindows.Any(); i++) await Task.Delay(10);
        await Assert.That(recorder.IsVisible).IsTrue();
        recorder.OwnedWindows.ShouldHaveSingleItem().Close(1);
        for (int i = 0; i < 50 && recorder.IsVisible; i++) await Task.Delay(10);
        await Assert.That(recorder.IsVisible).IsFalse();
        await Assert.That(recorder.HasRecording).IsFalse();
        await Assert.That(model.CanEdit).IsTrue();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task FailedReplayWriteCanBeRetriedAndIncludesLaterEdits()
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
        var recorder = new ReplayRecorderWindow(model, doc, () => Task.FromResult(false));
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            recorder.Show();
            await recorder.ToggleAsync();
            var target = Path.Combine(folder.FullName, "session.TEditReplay");
            await Assert.That(() =>
                recorder.SaveRecordingAsync(Path.Combine(folder.FullName, "missing", "session.TEditReplay"))).ThrowsExactly<DirectoryNotFoundException>();
            await Assert.That(recorder.HasRecording).IsTrue();
            doc.UndoManager.SaveTile(1, 1);
            world.Tiles[1, 1] = new Tile { Type = 1, IsActive = true };
            doc.UndoManager.SaveUndo();
            using (doc.TryBeginOperation(Language.plugin_replay_title)) await recorder.SaveRecordingAsync(target);
            await Assert.That(recorder.HasRecording).IsFalse();
            await Assert.That(ReplayCapture.Open(target).Player.FrameCount).IsEqualTo(1);
        }
        finally { recorder.Close(); folder.Delete(true); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task DebugLayoutUsesTextureOrAnimatedFrameStrideAndAccountsForStyleOffsets()
    {
        var sheet = new SpriteSheet { SizePixelsInterval = new(18, 18), SizeTexture = new(180, 360), SizeTiles = [new(2, 3)] };
        sheet.Styles.Add(new SpriteItem { UV = new(0, 72), SizeTiles = new(2, 3), SizePixelsInterval = sheet.SizePixelsInterval });
        await Assert.That(PluginEdits.SpriteLayout(sheet)).IsEqualTo((10, 20, 4));
        sheet.IsAnimated = true;
        await Assert.That(PluginEdits.SpriteLayout(sheet)).IsEqualTo((2, 3, 4));
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task WallRemovalAcceptsTheDisplayedLocalizedName()
    {
        using var model = Shell();
        var world = new World(90, 120, "test") { Tiles = new Tile[120, 90], Version = WorldConfiguration.CompatibleVersion };
        var doc = new DocumentViewModel(world, model.ToolSelection, model.ToolSelection.TilePicker);
        model.ReplaceDocument(doc);
        var wall = WorldConfiguration.WallProperties[1];
        string name = wall.LocalizedName;
        try
        {
            wall.LocalizedName = "Mur de pierre";
            world.Tiles[1, 1] = new Tile { Wall = 1, WallColor = 2 };
            await Assert.That(await TerrainTools.RemoveAsync(doc.Session, "", "mur de pierre")).IsEqualTo(1);
            await Assert.That(world.Tiles[1, 1].Wall).IsEqualTo(0);
            doc.NavigateHistory(0);
            await Assert.That(world.Tiles[1, 1].Wall).IsEqualTo(1);
        }
        finally { wall.LocalizedName = name; }
    }
}
