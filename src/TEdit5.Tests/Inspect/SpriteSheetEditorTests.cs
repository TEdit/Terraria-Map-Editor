using TUnit.Assertions.Enums;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TEdit.Common.Serialization;
using TEdit.Geometry;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit.Terraria.Objects;
using TEdit.Terraria.TModLoader;
using TEdit5.ViewModels.Inspect;
using TEdit5.Views.Inspect;

namespace TEdit5.Tests.Inspect;

public class SpriteSheetEditorTests
{
    private static TileProperty Sheet() => new()
    {
        Name = "Fixture:Cabinet",
        LocalizedName = "Cabinet",
        Id = 21,
        IsFramed = true,
        FrameSize = [new(2, 2), new(3, 2)],
        Frames =
        [
            new FrameProperty { Name = "Wood", Id = 5, SourceRect = [1, 2, 3, 4], OffsetPx = [1, 2] },
            new FrameProperty { Name = "Gold", Anchor = FrameAnchor.Bottom, UV = new(36, 0) }
        ]
    };

    [Test]
    public async Task CopyRoundTripsAndCannotReplaceFilesOrChangeTheCatalog()
    {
        var original = Sheet();
        var viewModel = new SpriteSheetEditorViewModel(original, 1);
        await Assert.That(viewModel.SelectedFrame!.Name).IsEqualTo("Gold");
        viewModel.SelectedFrame.Name = "Metal";
        viewModel.TextureGridY = 18;
        viewModel.CoordinateHeightsText = "16, 18";
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.json");
        try
        {
            await viewModel.ExportAsync(path);
            var json = await File.ReadAllTextAsync(path, TestContext.Current!.Execution.CancellationToken);
            var copy = JsonSerializer.Deserialize<ModTileOverrideFile>(json, TEditJsonSerializer.DefaultOptions)!;
            var sheet = copy.Tiles["Cabinet"];
            await Assert.That(sheet.CoordinateHeights!).IsEquivalentTo(new short[] { 16, 18 }, CollectionOrdering.Matching);
            await Assert.That(sheet.TextureGrid.Y).IsEqualTo(18);
            await Assert.That(sheet.FrameSize![1]).IsEqualTo(new Vector2Short(3, 2));
            await Assert.That(sheet.Frames![1].Name).IsEqualTo("Metal");
            await Assert.That(sheet.Frames[1].Anchor).IsEqualTo(FrameAnchor.Bottom);
            await Assert.That(sheet.Frames[0].SourceRect!).IsEquivalentTo([1, 2, 3, 4], CollectionOrdering.Matching);
            await Assert.That(sheet.Frames[0].Id).IsEqualTo(5);
            await Assert.That(original.Frames![1].Name).IsEqualTo("Gold");
            await Assert.That(original.TextureGrid.Y).IsEqualTo(16);
            viewModel.Remove(viewModel.SelectedFrame);
            await Assert.That(() => viewModel.ExportAsync(path)).ThrowsExactly<IOException>();
            await Assert.That(await File.ReadAllTextAsync(path, TestContext.Current!.Execution.CancellationToken)).IsEqualTo(json);
            viewModel.Reset();
            await Assert.That(viewModel.Frames.Count).IsEqualTo(2);
            await Assert.That(viewModel.SelectedFrame!.Name).IsEqualTo("Gold");
        }
        finally { File.Delete(path); }
    }

    [Test]
    public async Task WrappedSheetSelectionAndExportUseInverseCoordinates()
    {
        var tile = WorldConfiguration.TileProperties.First(t =>
            t.TextureWrap is { Axis: TextureWrapAxis.U, WrapThreshold: > 0, OffsetIncrement: > 0, ConditionalV: null });
        var wrap = tile.TextureWrap!;
        var model = new SpriteSheetEditorViewModel(tile)
        {
            FrameSizeX = 1, FrameSizeY = 1, TextureGridX = 1, TextureGridY = 1,
            FrameGapX = 0, FrameGapY = 0, IsAnimated = false
        };
        model.Regenerate(1, wrap.OffsetIncrement + 1);
        var frame = model.Frames.Last();
        await Assert.That(frame.ToFrameProperty().UV).IsEqualTo(new Vector2Short((short)wrap.WrapThreshold, 0));
        await Assert.That(model.TexturePosition(frame)).IsEqualTo(new Vector2Short(0, (short)wrap.OffsetIncrement));
    }

    [Test]
    [Arguments(false, 4)]
    [Arguments(true, 2)]
    public async Task FramesUseRowHeightsAndOmitStackedAnimationRows(bool animated, int count)
    {
        var model = new SpriteSheetEditorViewModel(Sheet())
        {
            CoordinateHeightsText = "16, 18", IsAnimated = animated
        };
        model.Regenerate(70, 74);
        await Assert.That(model.Frames.Count).IsEqualTo(count);
        await Assert.That(model.Frames[1].UvX).IsEqualTo(36);
        await Assert.That(model.Frames[0].PixelHeight).IsEqualTo(36);
        if (!animated) await Assert.That(model.Frames[2].UvY).IsEqualTo(38);
        model.CoordinateHeightsText = "";
        model.Regenerate(70, 70, single: true);
        await Assert.That(model.Frames.ShouldHaveSingleItem().SizeX).IsEqualTo(4);
        model.Regenerate(70, 70, new byte[70 * 70 * 4]);
        await Assert.That(model.FrameSizeX).IsEqualTo(1);
        await Assert.That(model.Frames.Count).IsEqualTo(animated ? 4 : 16);
    }

    [Test]
    [Arguments("16")]
    [Arguments("16,")]
    [Arguments("0,10")]
    [Arguments("16,40000")]
    public async Task InvalidRowHeightsAreRejected(string heights)
    {
        var vm = new SpriteSheetEditorViewModel(Sheet()) { CoordinateHeightsText = heights };
        await Assert.That(() => vm.BuildCopy()).ThrowsExactly<InvalidDataException>();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task EditorBindsTheSelectionAndResetsWithoutChangingItsSource()
    {
        var tile = Sheet();
        var dialog = new SpriteSheetEditorWindow(tile, 1);
        try
        {
            dialog.Show();
            Dispatcher.UIThread.RunJobs();
            var vm = dialog.DataContext.ShouldBeOfType<SpriteSheetEditorViewModel>();
            var list = dialog.FindControl<ListBox>("FrameList")!;
            await Assert.That(list.SelectedIndex).IsEqualTo(1);
            await Assert.That(dialog.FindControl<NumericUpDown>("FrameU")!.Value).IsEqualTo(36);
            dialog.FindControl<Button>("AddButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            dialog.FindControl<TextBox>("FrameName")!.Text = "New";
            dialog.FindControl<NumericUpDown>("FrameU")!.Value = 72;
            dialog.GetVisualDescendants().OfType<ComboBox>().Single().SelectedIndex = 2;
            Dispatcher.UIThread.RunJobs();
            await Assert.That(list.ItemCount).IsEqualTo(3);
            await Assert.That(list.SelectedIndex).IsEqualTo(2);
            await Assert.That(vm.SelectedFrame!.Name).IsEqualTo("New");
            await Assert.That(vm.SelectedFrame.UvX).IsEqualTo(72);
            await Assert.That(vm.SelectedFrame.Anchor).IsEqualTo(FrameAnchor.Right);
            await Assert.That(tile.Frames!.Count).IsEqualTo(2);
            var reset = dialog.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, Language.common_reset));
            reset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Assert.That(list.ItemCount).IsEqualTo(2);
            await Assert.That(list.SelectedIndex).IsEqualTo(1);
            await Assert.That(vm.SelectedFrame!.Anchor).IsEqualTo(FrameAnchor.Bottom);
        }
        finally { dialog.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task BrowserEnablesEditingOnlyWhenASheetIsSelected()
    {
        var tile = Sheet();
        var vm = new SpriteBrowserViewModel([tile]);
        var browser = new SpriteBrowser { DataContext = vm };
        var owner = new Window { Content = browser };
        try
        {
            owner.Show();
            var button = browser.FindControl<Button>("EditButton")!;
            await Assert.That(button.IsEnabled).IsFalse();
            vm.SelectedSheet = vm.Sheets.Single();
            await Assert.That(vm.SelectedTile).IsSameReferenceAs(tile);
            await Assert.That(button.IsEnabled).IsTrue();
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var dialog = owner.OwnedWindows.ShouldHaveSingleItem().ShouldBeOfType<SpriteSheetEditorWindow>();
            dialog.Close();
            vm.Clear();
            await Assert.That(button.IsEnabled).IsFalse();
        }
        finally { owner.Close(); }
    }
}
