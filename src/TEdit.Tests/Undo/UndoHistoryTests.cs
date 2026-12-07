using System.Globalization;
using System.Reactive.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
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
        var elapsed = TimeSpan.FromMilliseconds(100);
        using var undo = new UndoManager(world, null, () => { }, () => elapsed);

        await Commit("Pencil", 1);
        elapsed = TimeSpan.FromMilliseconds(1200);
        await Commit("Brush", 2);

        Assert.Equal(2, undo.CurrentIndex);
        Assert.Equal(0, undo.RedoCount);
        Assert.Equal(new[] { "Pencil", "Brush" }, undo.History.Select(entry => entry.Label));
        var first = undo.History[0];
        var second = undo.History[1];
        Assert.Equal("100ms", UndoHistoryEntry.FormatElapsed(first.Elapsed, CultureInfo.InvariantCulture));
        Assert.Equal("1.2s", UndoHistoryEntry.FormatElapsed(second.Elapsed, CultureInfo.InvariantCulture));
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
        Assert.Equal(TimeSpan.FromMilliseconds(100), first.Elapsed);
        Assert.Equal(TimeSpan.FromMilliseconds(1200), second.Elapsed);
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

    [Fact]
    public async Task SidebarEntriesNavigateBackwardAndForwardWithoutDiscardingHistory()
    {
        await ProductionExecutionTests.Ui.Value.InvokeAsync(async () =>
        {
            var world = TestWorldFactory.CreateSmallWorld();
            var vm = new WorldViewModel();
            try
            {
                vm.CurrentWorld = world;
                vm.PixelMap = new TEdit.Render.PixelMapManager();
                vm.PixelMap.InitializeBuffers(world.TilesWide, world.TilesHigh);

                for (int edit = 1; edit <= 3; edit++)
                {
                    vm.UndoManager.SaveTile(1, 1);
                    world.Tiles[1, 1].Wall = (ushort)edit;
                    await vm.UndoManager.SaveUndoAsync($"Edit {edit}");
                }

                var view = new UndoHistoryView { DataContext = vm };
                await Dispatcher.Yield(DispatcherPriority.DataBind);
                view.Measure(new Size(320, 500));
                view.Arrange(new Rect(0, 0, 320, 500));
                view.UpdateLayout();
                var entries = FindButtons(view.HistoryItems).ToArray();

                await Navigate(entries.Single(row => Equals(row.CommandParameter, 1)));
                Assert.Equal(1, vm.UndoManager.CurrentIndex);
                Assert.Equal(1, world.Tiles[1, 1].Wall);
                Assert.Equal(2, vm.UndoManager.RedoCount);

                await Navigate(view.StartHistoryButton);
                Assert.Equal(0, vm.UndoManager.CurrentIndex);
                Assert.Equal(0, world.Tiles[1, 1].Wall);

                await Navigate(entries.Single(row => Equals(row.CommandParameter, 3)));
                Assert.Equal(3, vm.UndoManager.CurrentIndex);
                Assert.Equal(3, world.Tiles[1, 1].Wall);
                Assert.Equal(3, vm.UndoManager.History.Count);

                async Task Navigate(Button button)
                {
                    Assert.Same(vm.NavigateUndoHistoryCommand, button.Command);
                    await vm.NavigateUndoHistoryCommand.Execute(Assert.IsType<int>(button.CommandParameter)).ToTask();
                }
            }
            finally
            {
                vm.CurrentWorld = null!;
            }
        }).Task.Unwrap().WaitAsync(TimeSpan.FromSeconds(15));
    }

    [Fact]
    public async Task SelectionChangesShareHistoryWithoutChangingTileBuffersOrSaveState()
    {
        await ProductionExecutionTests.Ui.Value.InvokeAsync(async () =>
        {
            var world = TestWorldFactory.CreateSmallWorld();
            var vm = new WorldViewModel { CurrentWorld = world };
            try
            {
                vm.PixelMap = new TEdit.Render.PixelMapManager();
                vm.PixelMap.InitializeBuffers(world.TilesWide, world.TilesHigh);

                vm.SelectEntireWorld();
                vm.SelectEntireWorld();
                Assert.Single(vm.UndoManager.History);
                Assert.False(vm.HasUnsavedUserChanges);
                Assert.Equal(0, vm.UndoManager.CurrentEditIndex);
                var selectedArea = vm.Selection.SelectionArea;

                await Edit(1);
                await vm.DeselectCommand.Execute().ToTask();
                vm.ClearSelection();
                await Edit(2);
                Assert.Equal(4, vm.UndoManager.CurrentIndex);
                Assert.Equal(2, vm.UndoManager.CurrentEditIndex);
                Assert.False(vm.Selection.IsActive);

                await vm.NavigateUndoHistoryCommand.Execute(1).ToTask();
                Assert.Equal(0, world.Tiles[1, 1].Wall);
                Assert.True(vm.Selection.IsActive);
                Assert.Equal(selectedArea, vm.Selection.SelectionArea);
                Assert.False(vm.HasUnsavedUserChanges);

                await vm.NavigateUndoHistoryCommand.Execute(4).ToTask();
                Assert.Equal(2, world.Tiles[1, 1].Wall);
                Assert.False(vm.Selection.IsActive);

                await vm.NavigateUndoHistoryCommand.Execute(1).ToTask();
                vm.ClearSelection();
                await Edit(3);
                await vm.NavigateUndoHistoryCommand.Execute(0).ToTask();
                await vm.NavigateUndoHistoryCommand.Execute(3).ToTask();
                Assert.Equal(3, world.Tiles[1, 1].Wall);
                Assert.False(vm.Selection.IsActive);
                Assert.Equal(3, vm.UndoManager.History.Count);

                async Task Edit(ushort wall)
                {
                    vm.UndoManager.SaveTile(1, 1);
                    world.Tiles[1, 1].Wall = wall;
                    await vm.UndoManager.SaveUndoAsync("Edit");
                }
            }
            finally
            {
                vm.CurrentWorld = null!;
            }
        }).Task.Unwrap().WaitAsync(TimeSpan.FromSeconds(15));
    }

    private static IEnumerable<Button> FindButtons(DependencyObject parent)
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is Button button)
                yield return button;
            foreach (var descendant in FindButtons(child))
                yield return descendant;
        }
    }
}
