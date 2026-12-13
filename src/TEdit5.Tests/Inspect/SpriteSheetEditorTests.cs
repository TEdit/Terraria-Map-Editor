using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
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

    [Fact]
    public async Task CopyRoundTripsAndCannotReplaceFilesOrChangeTheCatalog()
    {
        var original = Sheet();
        var viewModel = new SpriteSheetEditorViewModel(original, 1);
        Assert.Equal("Gold", viewModel.SelectedFrame!.Name);
        viewModel.SelectedFrame.Name = "Metal";
        viewModel.TextureGridY = 18;
        viewModel.CoordinateHeightsText = "16, 18";
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.json");
        try
        {
            await viewModel.ExportAsync(path);
            var json = await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);
            var copy = JsonSerializer.Deserialize<ModTileOverrideFile>(json, TEditJsonSerializer.DefaultOptions)!;
            var sheet = copy.Tiles["Cabinet"];
            Assert.Equal([16, 18], sheet.CoordinateHeights!);
            Assert.Equal(18, sheet.TextureGrid.Y);
            Assert.Equal(new Vector2Short(3, 2), sheet.FrameSize![1]);
            Assert.Equal("Metal", sheet.Frames![1].Name);
            Assert.Equal(FrameAnchor.Bottom, sheet.Frames[1].Anchor);
            Assert.Equal([1, 2, 3, 4], sheet.Frames[0].SourceRect!);
            Assert.Equal(5, sheet.Frames[0].Id);
            Assert.Equal("Gold", original.Frames![1].Name);
            Assert.Equal(16, original.TextureGrid.Y);
            viewModel.Remove(viewModel.SelectedFrame);
            await Assert.ThrowsAsync<IOException>(() => viewModel.ExportAsync(path));
            Assert.Equal(json, await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));
            viewModel.Reset();
            Assert.Equal(2, viewModel.Frames.Count);
            Assert.Equal("Gold", viewModel.SelectedFrame!.Name);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void WrappedSheetSelectionAndExportUseInverseCoordinates()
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
        Assert.Equal(new Vector2Short((short)wrap.WrapThreshold, 0), frame.ToFrameProperty().UV);
        Assert.Equal(new Vector2Short(0, (short)wrap.OffsetIncrement), model.TexturePosition(frame));
    }

    [Theory]
    [InlineData(false, 4)]
    [InlineData(true, 2)]
    public void FramesUseRowHeightsAndOmitStackedAnimationRows(bool animated, int count)
    {
        var model = new SpriteSheetEditorViewModel(Sheet())
        {
            CoordinateHeightsText = "16, 18", IsAnimated = animated
        };
        model.Regenerate(70, 74);
        Assert.Equal(count, model.Frames.Count);
        Assert.Equal(36, model.Frames[1].UvX);
        Assert.Equal(36, model.Frames[0].PixelHeight);
        if (!animated) Assert.Equal(38, model.Frames[2].UvY);
        model.CoordinateHeightsText = "";
        model.Regenerate(70, 70, single: true);
        Assert.Equal(4, Assert.Single(model.Frames).SizeX);
        model.Regenerate(70, 70, new byte[70 * 70 * 4]);
        Assert.Equal(1, model.FrameSizeX);
        Assert.Equal(animated ? 4 : 16, model.Frames.Count);
    }

    [Theory]
    [InlineData("16")]
    [InlineData("16,")]
    [InlineData("0,10")]
    [InlineData("16,40000")]
    public void InvalidRowHeightsAreRejected(string heights)
    {
        var vm = new SpriteSheetEditorViewModel(Sheet()) { CoordinateHeightsText = heights };
        Assert.Throws<InvalidDataException>(() => vm.BuildCopy());
    }

    [AvaloniaFact]
    public void EditorBindsTheSelectionAndResetsWithoutChangingItsSource()
    {
        var tile = Sheet();
        var dialog = new SpriteSheetEditorWindow(tile, 1);
        try
        {
            dialog.Show();
            Dispatcher.UIThread.RunJobs();
            var vm = Assert.IsType<SpriteSheetEditorViewModel>(dialog.DataContext);
            var list = dialog.FindControl<ListBox>("FrameList")!;
            Assert.Equal(1, list.SelectedIndex);
            Assert.Equal(36, dialog.FindControl<NumericUpDown>("FrameU")!.Value);
            dialog.FindControl<Button>("AddButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            dialog.FindControl<TextBox>("FrameName")!.Text = "New";
            dialog.FindControl<NumericUpDown>("FrameU")!.Value = 72;
            dialog.GetVisualDescendants().OfType<ComboBox>().Single().SelectedIndex = 2;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(3, list.ItemCount);
            Assert.Equal(2, list.SelectedIndex);
            Assert.Equal("New", vm.SelectedFrame!.Name);
            Assert.Equal(72, vm.SelectedFrame.UvX);
            Assert.Equal(FrameAnchor.Right, vm.SelectedFrame.Anchor);
            Assert.Equal(2, tile.Frames!.Count);
            var reset = dialog.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, Language.common_reset));
            reset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(2, list.ItemCount);
            Assert.Equal(1, list.SelectedIndex);
            Assert.Equal(FrameAnchor.Bottom, vm.SelectedFrame!.Anchor);
        }
        finally { dialog.Close(); }
    }

    [AvaloniaFact]
    public void BrowserEnablesEditingOnlyWhenASheetIsSelected()
    {
        var tile = Sheet();
        var vm = new SpriteBrowserViewModel([tile]);
        var browser = new SpriteBrowser { DataContext = vm };
        var owner = new Window { Content = browser };
        try
        {
            owner.Show();
            var button = browser.FindControl<Button>("EditButton")!;
            Assert.False(button.IsEnabled);
            vm.SelectedSheet = vm.Sheets.Single();
            Assert.Same(tile, vm.SelectedTile);
            Assert.True(button.IsEnabled);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var dialog = Assert.IsType<SpriteSheetEditorWindow>(Assert.Single(owner.OwnedWindows));
            dialog.Close();
            vm.Clear();
            Assert.False(button.IsEnabled);
        }
        finally { owner.Close(); }
    }
}
