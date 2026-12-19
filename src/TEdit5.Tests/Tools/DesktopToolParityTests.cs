using TEdit.Editor.Edits;
using TEdit.Editor.Search;
using TUnit.Assertions.Enums;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Text.Json;
using TEdit.Common.IO;
using TEdit.Editor;
using TEdit.Editor.Clipboard;
using TEdit.Editor.Undo;
using TEdit.Properties;
using TEdit.Scripting.Api;
using TEdit.Terraria;
using TEdit.Terraria.Objects;
using TEdit.Terraria.TModLoader;
using TEdit.ViewModel;
using TEdit5.Editor;
using TEdit5.Services;
using TEdit5.Services.Scripting;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Inspect;
using TEdit5.Views;
using TEdit5.Views.Inspect;
using TEdit5.Views.Tools;

namespace TEdit5.Tests.Tools;

public class DesktopToolParityTests
{
    private static MainWindowViewModel Create()
    {
        var tools = new ToolSelectionViewModel([new ArrowTool(), new PencilTool(), new BrushTool(), new PasteTool()]);
        var world = new World(40, 32, nameof(DesktopToolParityTests), 42)
        {
            Version = WorldConfiguration.CompatibleVersion,
            Tiles = new Tile[32, 40]
        };
        var model = new MainWindowViewModel(new DocumentService(), tools);
        model.ReplaceDocument(new(world, tools, tools.TilePicker));
        tools.TilePicker.TileStyleActive = true;
        tools.TilePicker.Tile = 1;
        return model;
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task DesktopPreferencesRoundTripPaintMaskBrushRouteAndPaste()
    {
        using var model = Create();
        var tools = model.ToolSelection;
        tools.Brush.Width = tools.Brush.Height = 9;
        tools.Brush.IsOutline = true;
        tools.Brush.Rotation = 30;
        tools.Brush.IsSpray = true;
        tools.MaskSettings.WallMaskValue = 2;
        tools.MaskSettings.WallMaskMode = MaskMode.Match;
        tools.SelectTool("Pencil");
        tools.SetWireMode45();
        tools.SetRouteVertical();
        tools.SelectTool("Brush");
        await Assert.That(tools.IsWireModeOff).IsTrue();
        tools.SetWireMode90();
        tools.SetRouteHorizontal();
        tools.WireChainMode = false;
        tools.InstantPaste = true;
        tools.TilePicker.TrackTunnelEnabled = false;
        tools.CapturePreferences(model.Preferences);

        var saved = JsonSerializer.Deserialize<EditorPreferences>(JsonSerializer.Serialize(model.Preferences))!;
        var copy = new ToolSelectionViewModel([new PencilTool(), new BrushTool()]);
        copy.RestorePreferences(saved);
        copy.SelectTool("Pencil");
        await Assert.That(copy.TilePicker.Tile).IsEqualTo(1);
        await Assert.That(copy.Brush.Width).IsEqualTo(9);
        await Assert.That(copy.Brush.IsOutline).IsTrue();
        await Assert.That(copy.Brush.IsSpray).IsTrue();
        await Assert.That(copy.Brush.Rotation).IsEqualTo(30);
        await Assert.That(copy.MaskSettings.WallMaskValue).IsEqualTo(2);
        await Assert.That(copy.MaskSettings.WallMaskMode).IsEqualTo(MaskMode.Match);
        await Assert.That(copy.IsWireMode45).IsTrue();
        await Assert.That(copy.VerticalFirst).IsTrue();
        copy.SelectTool("Brush");
        await Assert.That(copy.IsWireMode90).IsTrue();
        await Assert.That(copy.VerticalFirst).IsFalse();
        await Assert.That(copy.WireChainMode).IsFalse();
        await Assert.That(copy.InstantPaste).IsTrue();
        await Assert.That(copy.TilePicker.TrackTunnelEnabled).IsFalse();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task PencilRoutesTilesCancelsAnchorBeforeModeAndAcceptsControlDuringDrag()
    {
        using var model = Create();
        var doc = model.SelectedDocument!;
        var tools = model.ToolSelection;
        tools.SelectTool("Pencil");
        tools.SetWireMode90();
        tools.SetRouteHorizontal();
        var pencil = tools.ActiveTool.ShouldBeOfType<PencilTool>();
        await Assert.That(tools.ShowRoute).IsTrue();
        pencil.Start(doc.WorldEditor, new(2, 2), true, false);
        pencil.Finish();
        pencil.Start(doc.WorldEditor, new(6, 5), true, false);
        pencil.Finish();
        await Assert.That(doc.World.Tiles[5, 2].IsActive).IsTrue();
        await Assert.That(doc.World.Tiles[6, 4].IsActive).IsTrue();
        await Assert.That(doc.World.Tiles[2, 4].IsActive).IsFalse();
        tools.ResetRouting();
        await Assert.That(tools.RouteAnchor).IsNull();
        await Assert.That(tools.IsRouting).IsTrue();
        tools.ResetRouting();
        await Assert.That(tools.IsRouting).IsFalse();
        pencil.Start(doc.WorldEditor, new(2, 12), true, false);
        pencil.Drag(doc.WorldEditor, new(6, 13), true, false, KeyModifiers.Control);
        pencil.Finish();
        await Assert.That(doc.World.Tiles[6, 12].IsActive).IsTrue();
        await Assert.That(doc.World.Tiles[6, 13].IsActive).IsFalse();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task OverlappingOutlineStampsRetainPreviousEdgeAndUndoInOneStep()
    {
        using var model = Create();
        var doc = model.SelectedDocument!;
        var tools = model.ToolSelection;
        tools.SelectTool("Brush");
        tools.Brush.Shape = BrushShape.Square;
        tools.Brush.Width = tools.Brush.Height = 3;
        tools.Brush.IsOutline = true;
        tools.Brush.Outline = 1;
        var brush = tools.ActiveTool.ShouldBeOfType<BrushTool>();
        brush.Start(doc.WorldEditor, new(5, 5), true, false);
        brush.Drag(doc.WorldEditor, new(6, 5), true, false);
        brush.Finish();
        await Assert.That(doc.World.Tiles[5, 5].IsActive).IsFalse();
        await Assert.That(doc.World.Tiles[6, 5].IsActive).IsTrue();
        await Assert.That(doc.World.Tiles[7, 5].IsActive).IsTrue();
        doc.NavigateHistory(0);
        await Assert.That(doc.World.Tiles[6, 5].IsActive).IsFalse();
        await Assert.That(doc.World.Tiles[7, 5].IsActive).IsFalse();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task HistoryTemplateClearsRecycledRowBeforeDisplayingReplacementEdit()
    {
        using var model = Create();
        var panel = new HistoryPanel(model.SelectedDocument!);
        var list = panel.Children.OfType<ListBox>().Single();
        var template = list.ItemTemplate as IRecyclingDataTemplate;
        await Assert.That(template).IsNotNull();
        var redo = new UndoHistoryEntry(2, "Discarded", TimeSpan.Zero) { State = UndoHistoryState.Undone };
        var row = template.Build(redo, null).ShouldBeOfType<Button>();

        // A virtualized list can clear the old item before supplying the new branch.
        await Assert.That(template.Build(null, row)).IsNull();

        var edit = new UndoHistoryEntry(2, "Replacement", TimeSpan.Zero);
        var replacement = template.Build(edit, row).ShouldBeOfType<Button>();
        await Assert.That(AutomationProperties.GetName(replacement)).IsEqualTo(edit.Label);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task OpenRowNavigatesTheWholeDocumentWithoutCreatingAnEditOrChangingTheSavePoint()
    {
        using var model = Create();
        using var other = Create();
        var doc = model.SelectedDocument!;
        var panel = new HistoryPanel(doc);
        var list = panel.Children.OfType<ListBox>().Single();
        var window = new Window { Content = panel, Width = 248, Height = 320 };
        try
        {
            window.Show();
            var open = list.Items.Cast<UndoHistoryEntry>().ShouldHaveSingleItem();
            await Assert.That(open.Position).IsEqualTo(0);
            await Assert.That(open.Label).IsEqualTo(Language.menu_file_open);
            await Assert.That(open.State).IsEqualTo(UndoHistoryState.Current);
            await Assert.That(doc.UndoManager.HasHistory).IsFalse();

            void Edit(DocumentViewModel target, ushort wall)
            {
                target.UndoManager.SaveTile(5, 5);
                target.World.Tiles[5, 5].Wall = wall;
                target.UndoManager.SaveUndo(wall.ToString());
            }
            void Click(string name)
            {
                window.UpdateLayout();
                var row = list.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == name);
                row.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }

            Edit(other.SelectedDocument!, 3);
            Edit(doc, 1);
            doc.MarkSaved("test.wld");
            Edit(doc, 2);
            Click(open.Label);
            await Assert.That(doc.World.Tiles[5, 5].Wall).IsEqualTo(0);
            await Assert.That(open.State).IsEqualTo(UndoHistoryState.Current);
            await Assert.That(doc.UndoManager.RedoCount).IsEqualTo(2);
            await Assert.That(doc.IsModified).IsTrue();
            await Assert.That(other.SelectedDocument!.World.Tiles[5, 5].Wall).IsEqualTo(3);
            Click("1");
            await Assert.That(doc.IsModified).IsFalse();
            await Assert.That(open.State).IsEqualTo(UndoHistoryState.Applied);
            Click("2");
            await Assert.That(doc.World.Tiles[5, 5].Wall).IsEqualTo(2);
            Click(open.Label);
            Edit(doc, 4);
            await Assert.That(doc.IsModified).IsTrue();
            await Assert.That(doc.UndoManager.RedoCount).IsEqualTo(0);
            await Assert.That(list.Items.Cast<UndoHistoryEntry>().Last()).IsSameReferenceAs(open);
            await Assert.That(list.Items.Count).IsEqualTo(2);
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task InstantPasteStampsRepeatAndHistoryShowsNewestFirstAcrossBranches()
    {
        using var model = Create();
        var doc = model.SelectedDocument!;
        doc.SelectedSchematic = new ClipboardBuffer(new(2, 1));
        doc.SelectedSchematic.Tiles[0, 0].Wall = 3;
        doc.InstantPaste = true;
        doc.StartPaste();
        var paste = doc.Paste!;
        var panel = new HistoryPanel(doc);
        var window = new Window { Content = panel, Width = 380, Height = 640 };
        try
        {
            window.Show();
            var list = panel.GetVisualDescendants().OfType<ListBox>().Single();
            UndoHistoryEntry[] Entries() => list.Items.Cast<UndoHistoryEntry>().ToArray();
            doc.Selection.SetRectangle(new(3, 3), new(4, 4));
            paste.X = paste.Y = 5;
            await paste.StampAsync();
            await Assert.That(doc.Selection.IsActive).IsFalse();
            await Assert.That(doc.Paste).IsSameReferenceAs(paste);
            await Assert.That(doc.World.Tiles[5, 5].Wall).IsEqualTo(3);
            paste.X = 7;
            await paste.AcceptAsync();
            await Assert.That(doc.Paste).IsNull();
            await Assert.That(doc.World.Tiles[7, 5].Wall).IsEqualTo(3);
            await Assert.That(Entries().Select(e => e.Position)).IsEquivalentTo([2, 1, 0], CollectionOrdering.Matching);
            doc.NavigateHistory(1);
            await Assert.That(Entries()[0].State).IsEqualTo(UndoHistoryState.Undone);
            await Assert.That(doc.World.Tiles[7, 5].Wall).IsEqualTo(0);
            doc.StartPaste();
            doc.Paste!.X = 9;
            doc.Paste.Y = 5;
            await doc.Paste.AcceptAsync();
            await Assert.That(Entries().Select(e => e.Position)).IsEquivalentTo([2, 1, 0], CollectionOrdering.Matching);
            await Assert.That(Entries()[0].State).IsEqualTo(UndoHistoryState.Current);
            doc.NavigateHistory(0);
            await Assert.That(doc.World.Tiles[5, 5].Wall).IsEqualTo(0);
            await Assert.That(doc.World.Tiles[9, 5].Wall).IsEqualTo(0);
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task KeyboardGesturesInspectObjectsAndHonorRemappedToolAndPasteKeys()
    {
        using var model = Create();
        var doc = model.SelectedDocument!;
        var tools = model.ToolSelection;
        tools.SelectTool("Arrow");
        var chest = new Chest(3, 3);
        doc.World.Chests.Add(chest);
        doc.CursorTileCoordinate = new(3, 3);
        MainWindow.ExecuteEditorGesture((DocumentTool)tools.ActiveTool!, doc, "editor.secondary");
        await Assert.That(doc.Inspection.SelectedObject).IsSameReferenceAs(chest);
        var prefs = new EditorPreferences { Shortcuts = new() { ["tool.pencil"] = ["F8"], ["paste.accept"] = ["F7"] } };
        tools.RefreshToolTips(prefs);
        await Assert.That(tools.Slots.Single(s => s.Name == "Pencil").ToolTip).Contains("F8");
        await Assert.That(PasteStripView.CoordinateAction(prefs, new KeyEventArgs { Key = Key.F7 })).IsEqualTo("paste.accept");
        await Assert.That(PasteStripView.CoordinateAction(prefs, new KeyEventArgs { Key = Key.Enter })).IsNull();
    }

    [Test]
    public async Task ModMaterialsGroupByModAndRemainSearchableById()
    {
        var rows = TabbedMaterialPicker.GroupMods([new(123, "Z:Y", default), new(2, "A:C", default), new(1, "A:B", default)]).ToArray();
        await Assert.That(rows.Select(r => r.ModName)).IsEquivalentTo(["A", "A", "Z"], CollectionOrdering.Matching);
        await Assert.That(rows.Select(r => r.StartsModGroup)).IsEquivalentTo([true, false, true], CollectionOrdering.Matching);
        await Assert.That(rows[2].Matches("23")).IsTrue();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task ClipboardAndLocalScriptFilterWholeSpritesByAnchorUv()
    {
        using var model = Create();
        var doc = model.SelectedDocument!;
        for (int i = 0; i < 2; i++)
        {
            int left = 3 + 2 * i;
            doc.World.Chests.Add(new Chest(left, 4));
            for (int dx = 0; dx < 2; dx++)
            for (int dy = 0; dy < 2; dy++)
                doc.World.Tiles[left + dx, 4 + dy] = new Tile
                {
                    Type = 21, IsActive = true, U = (short)(36 * i + 18 * dx), V = (short)(18 * dy), Wall = 2
                };
        }
        var query = new WorldQuery([new(QueryCategory.Sprites, 21, "21", new(36, 0)), new(QueryCategory.Walls, 2, "2")]);
        doc.Inspection.Filter = new(query, false, 0, 0, FilterBackground.Normal, 0, true);
        doc.Inspection.IsFilterEnabled = true;
        doc.Selection.SetRectangle(new(3, 4), new(6, 5));
        var buffer = ClipboardPanel.CopySelection(doc);
        await Assert.That(buffer.Chests.ShouldHaveSingleItem().X).IsEqualTo(2);
        for (int x = 0; x < 4; x++)
        for (int y = 0; y < 2; y++)
        {
            await Assert.That(buffer.Tiles[x, y].IsActive).IsEqualTo(x >= 2);
            await Assert.That(buffer.Tiles[x, y].Wall).IsEqualTo(2);
            await Assert.That(doc.World.Tiles[x + 3, y + 4].IsActive).IsTrue();
        }

        // The script's pending row selection omits both anchors, unlike the editor selection.
        var selection = new Selection();
        selection.SetRectangle(new(3, 5), new(6, 5));
        using var host = new DocumentScriptHost(doc, null, model, doc.TryBeginOperation(nameof(ToolsApi))!,
            (_, _) => Task.FromResult(false));
        var api = new ToolsApi(new DocumentScriptToolsHost(host, selection, ".", default, null));
        api.CopySelection();
        var scripted = doc.Schematics.ShouldHaveSingleItem();
        await Assert.That(scripted.Size.Y).IsEqualTo(1);
        await Assert.That(scripted.Chests).IsEmpty();
        for (int x = 0; x < 4; x++)
            await Assert.That(scripted.Tiles[x, 0].IsActive).IsEqualTo(x >= 2);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task FramePrefixSearchPreservesIdAndCommitsOnlyOnSave()
    {
        using var model = Create();
        var doc = model.SelectedDocument!;
        var frame = new TileEntity { EntityType = TileEntityType.ItemFrame, NetId = 1, StackSize = 1 };
        doc.World.TileEntities.Add(frame);
        var editor = InspectPanelFactory.Create(SidebarTab.TileEntities, doc);
        var window = new Window { Width = 380, Height = 700, Content = editor };
        try
        {
            window.Show();
            window.UpdateLayout();
            var picker = window.GetVisualDescendants().OfType<SlotPicker<byte>>().Single();
            var flyout = picker.Flyout.ShouldBeOfType<Flyout>();
            picker.Focus();
            flyout.ShowAt(picker);
            Dispatcher.UIThread.RunJobs();
            var body = flyout.Content.ShouldBeOfType<DockPanel>();
            window.KeyTextInput("[2]");
            Dispatcher.UIThread.RunJobs();
            var prefix = body.Children.OfType<ListBox>().Single();
            await Assert.That(prefix.Items).HasSingleItem();
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            await Assert.That(frame.Prefix).IsEqualTo(0);
            SaveObject(window);
            await Assert.That(frame.Prefix).IsEqualTo(2);
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task ChristmasTreeCanClearAllFourDecorations()
    {
        using var model = Create();
        var doc = model.SelectedDocument!;
        doc.World.Tiles[2, 2] = new Tile { IsActive = true, Type = (ushort)TileType.ChristmasTree, U = 10, V = 1 };
        doc.Inspection.OpenObject(new TreeAnchor(2, 2));
        var editor = InspectPanelFactory.Create(SidebarTab.SpecialTiles, doc);
        var window = new Window { Width = 380, Height = 700, Content = editor };
        try
        {
            window.Show();
            window.UpdateLayout();
            var fields = window.GetVisualDescendants().OfType<ComboBox>().ToList();
            await Assert.That(fields.Count).IsEqualTo(4);
            foreach (var field in fields)
            {
                var empty = field.Items[0].ShouldBeOfType<XmasDecoProperty>();
                await Assert.That(empty.Value).IsEqualTo(0);
                await Assert.That(empty.LocalizedName).IsEqualTo(Language.common_none);
                field.SelectedIndex = 0;
            }
            SaveObject(window);
            await Assert.That(doc.World.Tiles[2, 2].V).IsEqualTo(0);
        }
        finally { window.Close(); }
    }

    private static void SaveObject(Window window) =>
        window.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, Language.specialtile_button_save))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task NbtSearchUpdatesOnTextChangeWithoutEnter()
    {
        using var model = Create();
        var doc = model.SelectedDocument!;
        doc.World.TwldData = new TwldData { RawTag = new TagCompound { ["counter"] = 1, ["label"] = "visible" } };
        var editor = new NbtExplorer { Document = doc };
        var tree = editor.FindControl<TreeView>("Tree")!;
        var search = editor.FindControl<TextBox>("Search")!;
        search.Text = "visible";
        Dispatcher.UIThread.RunJobs();
        await Assert.That(tree.Items).HasSingleItem();
        search.Text = "";
        Dispatcher.UIThread.RunJobs();
        await Assert.That(tree.Items.Count).IsEqualTo(2);
    }
}
