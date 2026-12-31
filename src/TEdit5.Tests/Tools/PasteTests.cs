using Avalonia.Controls;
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

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task PasteHonorsFlagsAndOperationGateAndCanBeUndoneAsOneEdit()
    {
        using var doc = CreateDocument();
        var paste = doc.Paste.ShouldBeOfType<PasteViewModel>();
        await Assert.That((paste.X, paste.Y)).IsEqualTo((9, 8));
        paste.X = 5;
        paste.Y = 7;
        paste.Options.PasteOverTiles = false;
        doc.World.Tiles[5, 7].Wall = 1;
        using (doc.TryBeginOperation(Language.common_apply))
            await paste.AcceptAsync();
        await Assert.That(doc.UndoManager.History).IsEmpty();
        (int, int, int, int) region = default;
        doc.TilesChanged += (x, y, height, width) => region = (x, y, height, width);
        await paste.AcceptAsync();
        await Assert.That(region).IsEqualTo((5, 7, 1, 2));
        await Assert.That(doc.Paste).IsNull();
        await Assert.That(doc.IsModified).IsTrue();
        await Assert.That(doc.World.Tiles[5, 7].Wall).IsEqualTo(1);
        await Assert.That(doc.World.Tiles[6, 7].Wall).IsEqualTo(4);
        await Assert.That(doc.UndoManager.History.ShouldHaveSingleItem().Label).IsEqualTo(Language.menu_edit_paste);
        doc.NavigateHistory(0);
        await Assert.That(doc.World.Tiles[6, 7].Wall).IsEqualTo(0);
        await Assert.That(doc.IsModified).IsFalse();
        await paste.AcceptAsync();
        await Assert.That(doc.World.Tiles[6, 7].Wall).IsEqualTo(0);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task ResizeUsesOriginalSchematicAndClipsNotificationToWorld()
    {
        using var doc = CreateDocument();
        var paste = doc.Paste.ShouldBeOfType<PasteViewModel>();
        paste.Width = 1;
        paste.Width = 4;
        paste.Height = 2;
        paste.X = 29;
        paste.Y = 31;
        (int, int, int, int) region = default;
        doc.TilesChanged += (x, y, height, width) => region = (x, y, height, width);
        await paste.AcceptAsync();
        await Assert.That(region).IsEqualTo((29, 31, 1, 3));
        await Assert.That(doc.World.Tiles[30, 31].Wall).IsEqualTo(3);
        await Assert.That(doc.World.Tiles[31, 31].Wall).IsEqualTo(4);
        await Assert.That(doc.SelectedSchematic!.Size.X).IsEqualTo(2);
        doc.NavigateHistory(0);
        await Assert.That(doc.World.Tiles[31, 31].Wall).IsEqualTo(0);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task StripTransformsOnlyTheDraftAndCancelRestoresContext()
    {
        using var doc = CreateDocument();
        var strip = new ContextStripView { DataContext = doc.ToolSelection };
        var window = new Window { Content = strip, Width = 1000, Height = 150 };
        window.Show();
        try
        {
            var view = strip.GetVisualDescendants().OfType<PasteStripView>().ShouldHaveSingleItem();
            var paste = view.DataContext.ShouldBeOfType<PasteViewModel>();
            int VisibleOptions() => view.GetVisualDescendants().OfType<CheckBox>().Count(c => c.IsEffectivelyVisible);
            await Assert.That(VisibleOptions()).IsEqualTo(7);
            doc.Selection.SetRectangle(new(8, 8), new(9, 9));
            await Assert.That(VisibleOptions()).IsEqualTo(8);
            paste.LimitToSelection = true;
            doc.Selection.IsActive = false;
            await Assert.That(paste.PreviewRegion()!.Count).IsEqualTo(0);
            await Assert.That(VisibleOptions()).IsEqualTo(8);
            paste.LimitToSelection = false;
            await Assert.That(VisibleOptions()).IsEqualTo(7);
            await Assert.That(paste.PreviewRegion()).IsNull();
            paste.FlipH();
            await Assert.That(paste.Buffer.Tiles[0, 0].Wall).IsEqualTo(4);
            await Assert.That(doc.SelectedSchematic!.Tiles[0, 0].Wall).IsEqualTo(3);
            paste.RotateCW();
            await Assert.That((paste.Width, paste.Height)).IsEqualTo((1, 2));
            paste.RotateCCW();
            await Assert.That((paste.Width, paste.Height)).IsEqualTo((2, 1));
            paste.Cancel();
            await Assert.That(doc.Paste).IsNull();
            window.UpdateLayout();
            await Assert.That(strip.GetVisualDescendants().OfType<PasteStripView>()).DoesNotContain(item => item.IsEffectivelyVisible);
            doc.StartPaste();
            window.UpdateLayout();
            await Assert.That(strip.GetVisualDescendants().OfType<PasteStripView>()).Contains(item => item.IsEffectivelyVisible);
            await Assert.That(doc.UndoManager.History).IsEmpty();
            await Assert.That(doc.World.Tiles[9, 8].Wall).IsEqualTo(0);
        }
        finally { window.Close(); }
    }
}
