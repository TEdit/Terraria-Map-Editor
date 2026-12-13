using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using TEdit.Editor.Clipboard;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Tools;
using TEdit5.Views.Tools;

namespace TEdit5.Tests.Tools;

public class PasteTests
{
    private static DocumentViewModel CreateDocument()
    {
        var tools = new ToolSelectionViewModel([]);
        var world = new World(32, 32, nameof(PasteTests), seed: 42)
        {
            Version = WorldConfiguration.CompatibleVersion,
            Tiles = new Tile[32, 32]
        };
        var source = new ClipboardBuffer(new(2, 1));
        source.Tiles[0, 0].Wall = 3;
        source.Tiles[1, 0].Wall = 4;
        var doc = new DocumentViewModel(world, tools, tools.TilePicker)
        {
            CursorTileCoordinate = new(9, 8),
            SelectedSchematic = source
        };
        tools.Document = doc;
        doc.StartPaste();
        return doc;
    }

    [AvaloniaFact]
    public async Task PasteHonorsFlagsAndOperationGateAndCanBeUndoneAsOneEdit()
    {
        using var doc = CreateDocument();
        var paste = Assert.IsType<PasteViewModel>(doc.Paste);
        Assert.Equal((9, 8), (paste.X, paste.Y));
        paste.X = 5;
        paste.Y = 7;
        paste.Options.PasteOverTiles = false;
        doc.World.Tiles[5, 7].Wall = 1;
        using (doc.TryBeginOperation(Language.common_apply))
            await paste.AcceptAsync();
        Assert.Empty(doc.UndoManager.History);
        (int, int, int, int) region = default;
        doc.TilesChanged += (x, y, height, width) => region = (x, y, height, width);
        await paste.AcceptAsync();
        Assert.Equal((5, 7, 1, 2), region);
        Assert.Null(doc.Paste);
        Assert.True(doc.IsModified);
        Assert.Equal(1, doc.World.Tiles[5, 7].Wall);
        Assert.Equal(4, doc.World.Tiles[6, 7].Wall);
        Assert.Equal(Language.menu_edit_paste, Assert.Single(doc.UndoManager.History).Label);
        doc.NavigateHistory(0);
        Assert.Equal(0, doc.World.Tiles[6, 7].Wall);
        Assert.False(doc.IsModified);
        await paste.AcceptAsync();
        Assert.Equal(0, doc.World.Tiles[6, 7].Wall);
    }

    [AvaloniaFact]
    public async Task ResizeUsesOriginalSchematicAndClipsNotificationToWorld()
    {
        using var doc = CreateDocument();
        var paste = Assert.IsType<PasteViewModel>(doc.Paste);
        paste.Width = 1;
        paste.Width = 4;
        paste.Height = 2;
        paste.X = 29;
        paste.Y = 31;
        (int, int, int, int) region = default;
        doc.TilesChanged += (x, y, height, width) => region = (x, y, height, width);
        await paste.AcceptAsync();
        Assert.Equal((29, 31, 1, 3), region);
        Assert.Equal(3, doc.World.Tiles[30, 31].Wall);
        Assert.Equal(4, doc.World.Tiles[31, 31].Wall);
        Assert.Equal(2, doc.SelectedSchematic!.Size.X);
        doc.NavigateHistory(0);
        Assert.Equal(0, doc.World.Tiles[31, 31].Wall);
    }

    [AvaloniaFact]
    public void StripTransformsOnlyTheDraftAndCancelRestoresContext()
    {
        using var doc = CreateDocument();
        var strip = new ContextStripView { DataContext = doc.ToolSelection };
        var window = new Window { Content = strip, Width = 1000, Height = 150 };
        window.Show();
        try
        {
            var view = Assert.Single(strip.GetVisualDescendants().OfType<PasteStripView>());
            var paste = Assert.IsType<PasteViewModel>(view.DataContext);
            Assert.Equal(7, view.GetVisualDescendants().OfType<CheckBox>().Count());
            paste.FlipH();
            Assert.Equal(4, paste.Buffer.Tiles[0, 0].Wall);
            Assert.Equal(3, doc.SelectedSchematic!.Tiles[0, 0].Wall);
            paste.RotateCW();
            Assert.Equal((1, 2), (paste.Width, paste.Height));
            paste.RotateCCW();
            Assert.Equal((2, 1), (paste.Width, paste.Height));
            paste.Cancel();
            Assert.Null(doc.Paste);
            window.UpdateLayout();
            Assert.DoesNotContain(strip.GetVisualDescendants().OfType<PasteStripView>(), item => item.IsEffectivelyVisible);
            doc.StartPaste();
            window.UpdateLayout();
            Assert.Contains(strip.GetVisualDescendants().OfType<PasteStripView>(), item => item.IsEffectivelyVisible);
            Assert.Empty(doc.UndoManager.History);
            Assert.Equal(0, doc.World.Tiles[9, 8].Wall);
        }
        finally { window.Close(); }
    }
}
