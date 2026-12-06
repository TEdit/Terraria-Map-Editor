using System.Windows.Threading;
using TEdit.Editor.Clipboard;
using TEdit.Editor.Undo;
using TEdit.Geometry;
using TEdit.Tests.Scripting;
using TEdit.View.Sidebar;
using TEdit.ViewModel;
using Xunit;

namespace TEdit.Tests.Undo;

[Collection("UndoManager replay")]
public sealed class UndoHistoryTests
{
    [Fact]
    public async Task UndoAndRedoRetainOperationNamesAndMoveCurrentPosition()
    {
        var world = TestWorldFactory.CreateSmallWorld();
        using var undo = new UndoManager(world, null, () => { });

        await Commit("Pencil", 1);
        await Commit("Brush", 2);

        Assert.Equal(2, undo.CurrentIndex);
        Assert.Equal(0, undo.RedoCount);
        Assert.Equal(new[] { "Pencil", "Brush" }, undo.History.Select(entry => entry.Label));
        var first = undo.History[0];
        var second = undo.History[1];
        Assert.Equal(UndoHistoryState.Applied, first.State);
        Assert.Equal(UndoHistoryState.Current, second.State);

        Assert.Single(undo.Undo());
        Assert.Equal(UndoHistoryState.Current, first.State);
        Assert.Equal(UndoHistoryState.Undone, second.State);
        Assert.Single(undo.Undo());
        Assert.Equal(0, undo.CurrentIndex);
        Assert.Equal(2, undo.RedoCount);
        Assert.All(undo.History, row => Assert.Equal(UndoHistoryState.Undone, row.State));

        Assert.Single(undo.Redo());
        Assert.Single(undo.Redo());
        Assert.Empty(undo.Redo());
        Assert.Equal(2, undo.CurrentIndex);
        Assert.Equal(0, undo.RedoCount);
        Assert.Same(first, undo.History[0]);
        Assert.Same(second, undo.History[1]);
        Assert.Equal(UndoHistoryState.Current, second.State);

        async Task Commit(string label, int x)
        {
            undo.SaveTile(x, 1);
            world.Tiles[x, 1].Wall = 1;
            await undo.SaveUndoAsync(label);
        }
    }

    [Fact]
    public async Task RapidCommitsCanBeReplayedWithoutWaitingBetweenEdits()
    {
        const int strokeCount = 64;
        var world = TestWorldFactory.CreateSmallWorld();
        using var undo = new UndoManager(world, null, () => { });

        for (int stroke = 1; stroke <= strokeCount; stroke++)
        {
            undo.SaveTile(1, 1);
            world.Tiles[1, 1].Wall = (ushort)stroke;
            undo.SaveUndo("Pencil");
        }

        Assert.Equal(strokeCount, undo.CurrentIndex);
        for (int stroke = strokeCount; stroke > 0; stroke--)
        {
            Assert.Single(await undo.UndoAsync(world));
            Assert.Equal(stroke - 1, world.Tiles[1, 1].Wall);
        }

        for (int stroke = 1; stroke <= strokeCount; stroke++)
        {
            Assert.Single(await undo.RedoAsync(world));
            Assert.Equal(stroke, world.Tiles[1, 1].Wall);
        }
    }

    [Fact]
    public async Task EmptyCommitKeepsRedoBranchAndNewEditReplacesIt()
    {
        var world = TestWorldFactory.CreateSmallWorld();
        using var undo = new UndoManager(world, null, () => { });
        undo.SaveTile(1, 1);
        world.Tiles[1, 1].Wall = 1;
        await undo.SaveUndoAsync("Pencil");

        Assert.Single(undo.Undo());
        await undo.SaveUndoAsync("Empty brush");
        Assert.Equal("Pencil", Assert.Single(undo.History).Label);
        Assert.Equal(1, undo.RedoCount);

        undo.SaveTile(2, 1);
        world.Tiles[2, 1].Wall = 1;
        await ((IUndoManager)undo).SaveUndoAsync("Fill");
        Assert.Equal("Fill", Assert.Single(undo.History).Label);
        Assert.Equal(0, undo.RedoCount);
        Assert.Empty(undo.Redo());

        undo.ClearHistory();
        Assert.Empty(undo.History);
        Assert.False(undo.HasHistory);
        Assert.Equal(0, undo.CurrentIndex);
        Assert.Equal(0, undo.RedoCount);
    }

    [Fact]
    public async Task SidebarShowsLatestEditFirstAndClearsWhenReplacingWorld()
    {
        var ui = ProductionExecutionTests.Ui.Value;
        await ui.InvokeAsync(async () =>
        {
            var vm = new WorldViewModel();
            var view = new UndoHistoryView { DataContext = vm };
            try
            {
                vm.CurrentWorld = TestWorldFactory.CreateSmallWorld();
                vm.UndoManager.SaveTile(1, 1);
                vm.CurrentWorld.Tiles[1, 1].Wall = 1;
                await vm.UndoManager.SaveUndoAsync();

                var buffer = ClipboardBuffer.GetSelectionBuffer(vm.CurrentWorld, new RectangleInt32(1, 1, 1, 1));
                vm.Clipboard.PasteBufferIntoWorld(vm.CurrentWorld, new Vector2Int32(2, 1), buffer);
                Assert.Equal(1, vm.CurrentWorld.Tiles[2, 1].Wall);

                await Dispatcher.Yield(DispatcherPriority.DataBind);
                Assert.Equal(new[] { TEdit.Properties.Language.menu_edit_paste, TEdit.Properties.Language.history_edit },
                    view.HistoryItems.Items.Cast<UndoHistoryEntry>().Select(row => row.Label));

                vm.CurrentWorld = TestWorldFactory.CreateSmallWorld();
                await Dispatcher.Yield(DispatcherPriority.DataBind);
                Assert.Empty(vm.UndoManager.History);
                Assert.Empty(view.HistoryItems.Items);
            }
            finally
            {
                vm.CurrentWorld = null!;
            }
        }).Task.Unwrap();
    }
}
