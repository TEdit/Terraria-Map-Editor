using TEdit.Editor.Search;
using TUnit.Assertions.Enums;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using TEdit.Editor.Clipboard;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Inspect;
using TEdit5.Views;

namespace TEdit5.Tests.Clipboard;

public class ClipboardPanelTests
{
    private static DocumentViewModel Create()
    {
        var tools = new ToolSelectionViewModel([]);
        var world = new World(40, 50, nameof(ClipboardPanelTests))
        {
            Tiles = new Tile[50, 40], Version = WorldConfiguration.CompatibleVersion
        };
        return new DocumentViewModel(world, tools, tools.TilePicker);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task PreviewBoundsBothAxesAndCancels()
    {
        var buffer = new ClipboardBuffer(new(1024, 80));
        buffer.Tiles[0, 0] = new Tile { IsActive = true, Type = 1 };
        var image = SchematicPreview.Sample(buffer, default);
        await Assert.That(image.Size).IsEqualTo(new PixelSize(256, 20));
        await Assert.That(image.Pixels.Length).IsEqualTo(5120);
        await Assert.That(image.Pixels[1]).IsNotEqualTo(image.Pixels[0]);
        var narrow = new ClipboardBuffer(new(1, 2000));
        await Assert.That(SchematicPreview.Sample(narrow, default).Size).IsEqualTo(new PixelSize(1, 256));
        await Assert.That(() => SchematicPreview.Sample(buffer, new CancellationToken(true))).ThrowsExactly<OperationCanceledException>();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task MultiImportKeepsOrderAndContinuesPastUnreadableFile()
    {
        using var doc = Create();
        var panel = new ClipboardPanel(doc);
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var paths = new[] { "first", "bad", "last" }.Select(n => Path.Combine(folder.FullName, n + ".TEditSch")).ToArray();
            var item = new ClipboardBuffer(new(3, 2));
            item.Tiles[1, 1] = new Tile { IsActive = true, Type = 1 };
            item.Save(paths[0], doc.World.Version);
            File.WriteAllBytes(paths[1], []);
            item.Save(paths[2], doc.World.Version);
            var errors = new List<string>();
            await panel.ImportAsync(paths, error => { errors.Add(error); return Task.CompletedTask; });
            await Assert.That(errors.ShouldHaveSingleItem()).Contains("bad.TEditSch");
            await Assert.That(doc.Schematics.Select(s => s.Name)).IsEquivalentTo(new[] { "first", "last" }, CollectionOrdering.Matching);
            await Assert.That(doc.Schematics[1].Tiles[1, 1].Type).IsEqualTo(1);
            await Assert.That(doc.SelectedSchematic).IsSameReferenceAs(doc.Schematics[1]);
            await Assert.That(doc.Operation).IsNull();
            await Assert.That(doc.IsModified).IsFalse();
        }
        finally { folder.Delete(true); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task FilterRemovesOnlyUnselectedLayersWithoutChangingSource()
    {
        using var doc = Create();
        var original = new Tile { IsActive = true, Type = 1, Wall = 3, WireYellow = true, WireGreen = true,
            LiquidAmount = 100, LiquidType = LiquidType.Water };
        doc.World.Tiles[10, 5] = original;
        doc.Selection.SetRectangle(new(10, 5), new(10, 5));
        var query = new WorldQuery([new(QueryCategory.Walls, 3, "wall"), new(QueryCategory.Wires, 4, "yellow")]);
        doc.Inspection.Filter = new(query, false, 0, 0, FilterBackground.Normal, 0, true);
        await Assert.That(ClipboardPanel.CopySelection(doc).Tiles[0, 0]).IsEqualTo(original);
        doc.Inspection.IsFilterEnabled = true;
        var tile = ClipboardPanel.CopySelection(doc).Tiles[0, 0];
        await Assert.That(tile.IsActive).IsFalse();
        await Assert.That(tile.LiquidAmount).IsEqualTo(0);
        await Assert.That(tile.WireYellow).IsTrue();
        await Assert.That(tile.WireGreen).IsFalse();
        await Assert.That(tile.Wall).IsEqualTo(3);
        await Assert.That(doc.World.Tiles[10, 5]).IsEqualTo(original);
        doc.Inspection.Filter = doc.Inspection.Filter with { FilterClipboard = false };
        await Assert.That(ClipboardPanel.CopySelection(doc).Tiles[0, 0]).IsEqualTo(original);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void CompactClipboardShowsAllPasteOptionsAndMakesRoomForTheFirstSchematic()
    {
        using var doc = Create();
        var panel = new ClipboardPanel(doc);
        var owner = new Window { Width = 358, Height = 280, Content = panel };
        try
        {
            owner.Show();
            owner.UpdateLayout();
            var options = panel.GetVisualDescendants().OfType<CheckBox>().Where(c => c.IsEffectivelyVisible).ToArray();
            options.Length.ShouldBe(7);
            foreach (var option in options)
            {
                (option.TranslatePoint(default, owner)!.Value.Y + option.Bounds.Height).ShouldBeLessThanOrEqualTo(owner.Bounds.Height);
                option.FindAncestorOfType<ScrollViewer>().ShouldBeNull();
            }
            doc.Schematics.Add(new ClipboardBuffer(new(8, 4)));
            owner.UpdateLayout();
            var button = panel.GetVisualDescendants().OfType<Button>().Single(b => b.Flyout is Flyout);
            button.IsEffectivelyVisible.ShouldBeTrue();
            var flyout = button.Flyout.ShouldBeOfType<Flyout>();
            flyout.ShowAt(button);
            try
            {
                var view = flyout.Content.ShouldBeOfType<TEdit5.Views.Tools.PasteOptionsView>();
                view.DataContext.ShouldBeSameAs(doc.PasteOptions);
                view.GetVisualDescendants().OfType<CheckBox>().Count().ShouldBe(7);
            }
            finally { flyout.Hide(); }
            doc.Schematics.Clear();
            owner.UpdateLayout();
            button.IsVisible.ShouldBeFalse();
            options.All(c => c.IsEffectivelyVisible).ShouldBeTrue();
        }
        finally { owner.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task CompactRowKeepsAllActionsVisibleAndReleasesImageOnReplacement()
    {
        using var doc = Create();
        var item = new ClipboardBuffer(new(8, 4)) { Name = new string('x', 150) };
        item.Tiles[0, 0] = new Tile { Type = 1, IsActive = true };
        doc.Schematics.Add(item);
        var panel = new ClipboardPanel(doc);
        var owner = new Window { Width = 350, Height = 280, Content = panel };
        try
        {
            owner.Show();
            owner.UpdateLayout();
            var preview = panel.GetVisualDescendants().OfType<SchematicPreview>().ShouldHaveSingleItem();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (preview.Source == null) await Task.Delay(10, timeout.Token);
            var buttons = preview.FindAncestorOfType<ListBoxItem>()!.GetVisualDescendants()
                .OfType<Button>().Where(button => button.Content is PathIcon).ToArray();
            await Assert.That(buttons.Length).IsEqualTo(6);
            foreach (var button in buttons)
            {
                var point = button.TranslatePoint(default, owner)!.Value;
                (point.X >= 0 && point.X + button.Bounds.Width <= owner.Bounds.Width).ShouldBeTrue();
                (point.Y >= 0 && point.Y + button.Bounds.Height <= owner.Bounds.Height).ShouldBeTrue();
                (button.Bounds.Width >= 30).ShouldBeTrue();
            }
            var rotate = buttons.Single(b => AutomationProperties.GetName(b) == Language.tool_clipboard_rotate);
            rotate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            owner.UpdateLayout();
            await Assert.That(preview.Source).IsNull();
            await Assert.That(doc.SelectedSchematic!.Size.X).IsEqualTo(4);
            await Assert.That(doc.SelectedSchematic.Size.Y).IsEqualTo(8);
            await Assert.That(doc.SelectedSchematic.Name).IsEqualTo(item.Name);
            var paste = panel.GetVisualDescendants().OfType<Button>()
                .Single(b => AutomationProperties.GetName(b) == Language.tool_clipboard_paste);
            paste.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Assert.That(doc.Paste).IsNotNull();
        }
        finally { owner.Close(); }
    }
}
