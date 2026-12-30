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
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Inspect;
using TEdit5.Views;

namespace TEdit5.Tests.Clipboard;

public class ClipboardPanelTests
{
    private static DocumentViewModel Create(ToolSelectionViewModel? tools = null)
    {
        tools ??= new ToolSelectionViewModel([]);
        var world = new World(40, 50, nameof(ClipboardPanelTests))
        {
            Tiles = new Tile[50, 40], Version = WorldConfiguration.CompatibleVersion
        };
        return new DocumentViewModel(world, tools, tools.TilePicker);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task SwitchingWorldsKeepsClipboardAndStartsNewPasteHistory()
    {
        var tools = new ToolSelectionViewModel([]);
        using var window = new MainWindowViewModel(new DocumentService(), tools);
        var first = Create(tools);
        window.ReplaceDocument(first);
        first.World.Tiles[3, 4].Wall = 2;
        first.Selection.SetRectangle(new(3, 4), new(3, 4));
        var copied = ClipboardPanel.CopySelection(first);
        var other = new ClipboardBuffer(new(2, 1));
        first.Schematics.Add(copied);
        first.Schematics.Add(other);
        first.SelectedSchematic = copied;
        first.StartPaste();
        first.Paste.ShouldNotBeNull();

        var next = Create(tools);
        window.ReplaceDocument(next);
        next.Schematics.ToArray().ShouldBe(new[] { copied, other });
        next.SelectedSchematic.ShouldBeSameAs(copied);
        next.Paste.ShouldBeNull();
        next.Selection.IsActive.ShouldBeFalse();
        next.UndoManager.History.ShouldBeEmpty();
        next.IsModified.ShouldBeFalse();

        next.StartPaste();
        var paste = next.Paste.ShouldNotBeNull();
        paste.X = 6;
        paste.Y = 7;
        await paste.AcceptAsync();
        next.World.Tiles[6, 7].Wall.ShouldBe((ushort)2);
        next.NavigateHistory(0);
        next.World.Tiles[6, 7].Wall.ShouldBe((ushort)0);
        next.NavigateHistory(1);
        next.World.Tiles[6, 7].Wall.ShouldBe((ushort)2);
        first.World.Tiles[6, 7].Wall.ShouldBe((ushort)0);

        next.Schematics.Clear();
        var last = Create(tools);
        window.ReplaceDocument(last);
        last.Schematics.ShouldBeEmpty();
        last.SelectedSchematic.ShouldBeNull();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task SwitchingWorldsDoesNotReinterpretModMaterials()
    {
        const ushort id = 30001;
        var tools = new ToolSelectionViewModel([]);
        using var window = new MainWindowViewModel(new DocumentService(), tools);
        DocumentViewModel Modded(string mod, ushort target = id)
        {
            var doc = Create(tools);
            doc.World.IsTModLoader = true;
            doc.World.TwldData = new()
            {
                TileMap = [new() { ModName = mod, Name = "Brick" }],
                WallMap = [new() { ModName = mod, Name = "Fence" }],
                VirtualTileIdToMapIndex = { [target] = 0 },
                VirtualWallIdToMapIndex = { [target] = 0 }
            };
            return doc;
        }
        var first = Modded("First");
        window.ReplaceDocument(first);
        var tile = new ClipboardBuffer(new(3, 1)) { Name = "Mixed materials" };
        tile.Tiles[0, 0] = new Tile { IsActive = true, Type = id, Wall = 2 };
        tile.Tiles[1, 0] = new Tile { IsActive = true, Type = 40, Wall = id };
        tile.Tiles[2, 0] = new Tile { IsActive = true, Type = id };
        var vanilla = new ClipboardBuffer(new(1, 1)) { Name = "Vanilla" };
        first.Schematics.Add(tile);
        first.Schematics.Add(vanilla);
        first.SelectedSchematic = tile;
        var same = Modded("First", 30002);
        window.ReplaceDocument(same);
        same.SelectedSchematic.ShouldBeSameAs(tile);
        same.StartPaste();
        await same.Paste!.AcceptAsync();
        same.World.Tiles[0, 0].Type.ShouldBe((ushort)30002);
        same.World.Tiles[1, 0].Wall.ShouldBe((ushort)30002);
        foreach (bool modded in new[] { true, false })
        {
            var other = modded ? Modded("Other") : Create(tools);
            window.ReplaceDocument(other);
            other.Schematics.Count.ShouldBe(2);
            var panel = new ClipboardPanel(other);
            var owner = new Window { Width = 365, Height = 480, Content = panel };
            try
            {
                owner.Show();
                owner.UpdateLayout();
                panel.GetVisualDescendants().OfType<PathIcon>().Count(icon =>
                    AutomationProperties.GetName(icon) == Language.tool_clipboard_missing_mods).ShouldBe(1);
            }
            finally { owner.Close(); }
            var original = new Tile { IsActive = true, Type = 1, Wall = 4, WireBlue = true };
            for (int x = 0; x < 3; x++) other.World.Tiles[x, 0] = original;
            other.StartPaste();
            await other.Paste!.AcceptAsync();
            other.World.Tiles[0, 0].Type.ShouldBe((ushort)1);
            other.World.Tiles[0, 0].Wall.ShouldBe((ushort)2);
            other.World.Tiles[0, 0].WireBlue.ShouldBeTrue();
            other.World.Tiles[1, 0].Type.ShouldBe((ushort)40);
            other.World.Tiles[1, 0].Wall.ShouldBe((ushort)4);
            other.World.Tiles[2, 0].ShouldBe(original);
            other.NavigateHistory(0);
            for (int x = 0; x < 3; x++) other.World.Tiles[x, 0].ShouldBe(original);
        }
        tile.Tiles[0, 0].Type.ShouldBe(id);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task MissingWallHonorsSpriteAndWireOptionsWithoutEmptyHistory()
    {
        using var doc = Create();
        var buffer = new ClipboardBuffer(new(1, 1));
        buffer.Tiles[0, 0] = new Tile { IsActive = true, Type = 40, Wall = 30001, Actuator = true };
        doc.Schematics.Add(buffer);
        doc.SelectedSchematic = buffer;
        doc.World.Tiles[0, 0] = new Tile { IsActive = true, Type = 1, Wall = 4 };
        doc.PasteOptions.PasteTiles = false;
        doc.PasteOptions.PasteWires = false;
        doc.StartPaste();
        await doc.Paste!.AcceptAsync();
        doc.UndoManager.History.ShouldBeEmpty();
        doc.PasteOptions.PasteWires = true;
        doc.PasteOptions.PasteSprites = false;
        doc.StartPaste();
        await doc.Paste!.AcceptAsync();
        doc.World.Tiles[0, 0].Actuator.ShouldBeTrue();
        doc.World.Tiles[0, 0].Wall.ShouldBe((ushort)4);
        doc.World.Tiles[0, 0].Type.ShouldBe((ushort)1);
        doc.UndoManager.History.ShouldHaveSingleItem();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void ChestWithModItemWarnsOnlyWhenItsModIsMissing()
    {
        using var doc = Create();
        var buffer = new ClipboardBuffer(new(2, 2));
        var chest = new Chest();
        chest.Items[0].ModName = "Example";
        buffer.Chests.Add(chest);
        doc.Schematics.Add(buffer);
        buffer.Materials.Resolve(null).MissingItems.ShouldBeTrue();
        buffer.Materials.Resolve(null).MissingMaterials.ShouldBeFalse();
        buffer.Materials.Resolve(new()).Missing.ShouldBeTrue();
        buffer.Materials.Resolve(new() { TileMap = [new() { ModName = "Example" }] }).Missing.ShouldBeFalse();
        buffer.Rotate().Materials.Resolve(null).ShouldBeNull();
        buffer.Resize(1, 1).Materials.Resolve(null).ShouldBeNull();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void UnnamedModTilesCannotReuseDestinationIds()
    {
        using var doc = Create();
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(folder.FullName, "unnamed.TEditSch");
            var item = new ClipboardBuffer(new(1, 1));
            item.Tiles[0, 0] = new Tile { IsActive = true, Type = 30000, Wall = 2 };
            item.Save(path, doc.World.Version);
            doc.World.TwldData = new()
            {
                TileMap = [new() { ModName = "Other", Name = "Brick" }],
                MapIndexToVirtualTileId = { [0] = 30000 },
                VirtualTileIdToMapIndex = { [30000] = 0 }
            };
            var loaded = ClipboardBuffer.Load(path, doc.World.TwldData);
            loaded.Materials.Resolve(doc.World.TwldData).MissingMaterials.ShouldBeTrue();
            doc.World.Tiles[0, 0] = new Tile { IsActive = true, Type = 1 };
            loaded.Paste(doc.World, new(0, 0), null, doc.PasteOptions);
            doc.World.Tiles[0, 0].Type.ShouldBe((ushort)1);
            doc.World.Tiles[0, 0].Wall.ShouldBe((ushort)2);
        }
        finally { folder.Delete(true); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void ImportDoesNotMergeMissingMaterialWithRemappedTile()
    {
        using var doc = Create();
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(folder.FullName, "two.TEditSch");
            var item = new ClipboardBuffer(new(2, 1));
            item.Tiles[0, 0] = new Tile { IsActive = true, Type = 30000 };
            item.Tiles[1, 0] = new Tile { IsActive = true, Type = 30001 };
            item.Save(path, doc.World.Version, new()
            {
                TileMap = [new() { ModName = "A", Name = "Brick" }, new() { ModName = "B", Name = "Brick" }],
                MapIndexToVirtualTileId = { [0] = 30000, [1] = 30001 }
            });
            doc.World.TwldData = new()
            {
                TileMap = [new() { ModName = "A", Name = "Brick" }],
                MapIndexToVirtualTileId = { [0] = 30001 },
                VirtualTileIdToMapIndex = { [30001] = 0 }
            };
            var loaded = ClipboardBuffer.Load(path, doc.World.TwldData);
            doc.World.Tiles[1, 0] = new Tile { IsActive = true, Type = 1 };
            loaded.Paste(doc.World, new(0, 0), null, doc.PasteOptions);
            doc.World.Tiles[0, 0].Type.ShouldBe((ushort)30001);
            doc.World.Tiles[1, 0].Type.ShouldBe((ushort)1);
        }
        finally { folder.Delete(true); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task ImportedSchematicKeepsSourceMaterialNamesWhenExportedFromVanilla()
    {
        using var doc = Create();
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(folder.FullName, "mod.TEditSch");
            var copy = Path.Combine(folder.FullName, "copy.TEditSch");
            var item = new ClipboardBuffer(new(2, 1));
            item.Tiles[0, 0] = new Tile { IsActive = true, Type = 30000, Wall = 30001 };
            item.Tiles[1, 0] = new Tile { IsActive = true, Type = 40 };
            item.Save(path, doc.World.Version, new()
            {
                TileMap = [new() { ModName = "Test", Name = "Brick" }],
                WallMap = [new() { ModName = "Test", Name = "Fence" }],
                MapIndexToVirtualTileId = { [0] = 30000 },
                MapIndexToVirtualWallId = { [0] = 30001 }
            });
            await new ClipboardPanel(doc).ImportAsync([path], error => throw new InvalidDataException(error));
            var imported = doc.Schematics.ShouldHaveSingleItem();
            imported.Materials.Resolve(null).Missing.ShouldBeTrue();
            imported.Save(copy, doc.World.Version);
            var loaded = ClipboardBuffer.Load(copy, new()
            {
                TileMap = [new() { ModName = "Test", Name = "Brick" }],
                WallMap = [new() { ModName = "Test", Name = "Fence" }],
                MapIndexToVirtualTileId = { [0] = 30004 },
                MapIndexToVirtualWallId = { [0] = 30005 }
            });
            loaded.Tiles[0, 0].Type.ShouldBe((ushort)30004);
            loaded.Tiles[0, 0].Wall.ShouldBe((ushort)30005);
            loaded.Tiles[1, 0].Type.ShouldBe((ushort)40);
            doc.World.Tiles[0, 0] = new Tile { IsActive = true, Type = 1, Wall = 2 };
            loaded.Paste(doc.World, new(0, 0), null, doc.PasteOptions);
            doc.World.Tiles[0, 0].Type.ShouldBe((ushort)1);
            doc.World.Tiles[0, 0].Wall.ShouldBe((ushort)2);
            doc.World.Tiles[1, 0].Type.ShouldBe((ushort)40);
        }
        finally { folder.Delete(true); }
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
