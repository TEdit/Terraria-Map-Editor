using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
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

    [AvaloniaFact]
    public void PreviewBoundsBothAxesAndCancels()
    {
        var buffer = new ClipboardBuffer(new(1024, 80));
        buffer.Tiles[0, 0] = new Tile { IsActive = true, Type = 1 };
        var image = SchematicPreview.Sample(buffer, default);
        Assert.Equal(new PixelSize(256, 20), image.Size);
        Assert.Equal(5120, image.Pixels.Length);
        Assert.NotEqual(image.Pixels[0], image.Pixels[1]);
        var narrow = new ClipboardBuffer(new(1, 2000));
        Assert.Equal(new PixelSize(1, 256), SchematicPreview.Sample(narrow, default).Size);
        Assert.Throws<OperationCanceledException>(() => SchematicPreview.Sample(buffer, new CancellationToken(true)));
    }

    [AvaloniaFact]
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
            Assert.Contains("bad.TEditSch", Assert.Single(errors));
            Assert.Equal(new[] { "first", "last" }, doc.Schematics.Select(s => s.Name));
            Assert.Equal(1, doc.Schematics[1].Tiles[1, 1].Type);
            Assert.Same(doc.Schematics[1], doc.SelectedSchematic);
            Assert.Null(doc.Operation);
            Assert.False(doc.IsModified);
        }
        finally { folder.Delete(true); }
    }

    [AvaloniaFact]
    public void FilterRemovesOnlyUnselectedLayersWithoutChangingSource()
    {
        using var doc = Create();
        var original = new Tile { IsActive = true, Type = 1, Wall = 3, WireYellow = true, WireGreen = true,
            LiquidAmount = 100, LiquidType = LiquidType.Water };
        doc.World.Tiles[10, 5] = original;
        doc.Selection.SetRectangle(new(10, 5), new(10, 5));
        var query = new WorldQuery([new(QueryCategory.Walls, 3, "wall"), new(QueryCategory.Wires, 4, "yellow")]);
        doc.Inspection.Filter = new(query, false, 0, 0, FilterBackground.Normal, 0, true);
        Assert.Equal(original, ClipboardPanel.CopySelection(doc).Tiles[0, 0]);
        doc.Inspection.IsFilterEnabled = true;
        var tile = ClipboardPanel.CopySelection(doc).Tiles[0, 0];
        Assert.False(tile.IsActive);
        Assert.Equal(0, tile.LiquidAmount);
        Assert.True(tile.WireYellow);
        Assert.False(tile.WireGreen);
        Assert.Equal(3, tile.Wall);
        Assert.Equal(original, doc.World.Tiles[10, 5]);
        doc.Inspection.Filter = doc.Inspection.Filter with { FilterClipboard = false };
        Assert.Equal(original, ClipboardPanel.CopySelection(doc).Tiles[0, 0]);
    }

    [AvaloniaFact]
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
            var preview = Assert.Single(panel.GetVisualDescendants().OfType<SchematicPreview>());
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (preview.Source == null) await Task.Delay(10, timeout.Token);
            var buttons = preview.FindAncestorOfType<ListBoxItem>()!.GetVisualDescendants()
                .OfType<Button>().Where(button => button.Content is PathIcon).ToArray();
            Assert.Equal(6, buttons.Length);
            Assert.All(buttons, button =>
            {
                var point = button.TranslatePoint(default, owner)!.Value;
                Assert.True(point.X >= 0 && point.X + button.Bounds.Width <= owner.Bounds.Width);
                Assert.True(point.Y >= 0 && point.Y + button.Bounds.Height <= owner.Bounds.Height);
                Assert.True(button.Bounds.Width >= 30);
            });
            var rotate = buttons.Single(b => AutomationProperties.GetName(b) == Language.tool_clipboard_rotate);
            rotate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            owner.UpdateLayout();
            Assert.Null(preview.Source);
            Assert.Equal(4, doc.SelectedSchematic!.Size.X);
            Assert.Equal(8, doc.SelectedSchematic.Size.Y);
            Assert.Equal(item.Name, doc.SelectedSchematic.Name);
            var paste = panel.GetVisualDescendants().OfType<Button>()
                .Single(b => AutomationProperties.GetName(b) == Language.tool_clipboard_paste);
            paste.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.NotNull(doc.Paste);
        }
        finally { owner.Close(); }
    }
}
