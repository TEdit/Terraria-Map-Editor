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
using Shouldly;

namespace TEdit.Tests.Undo;

[NotInParallel]
public sealed class UndoHistoryTests
{
    [Test]
    public async Task UndoAndRedoRetainOperationNamesAndMoveCurrentPosition()
    {
        var world = TestWorldFactory.CreateSmallWorld();
        var elapsed = TimeSpan.FromMilliseconds(100);
        using var undo = new UndoManager(world, null, () => { }, () => elapsed);

        await Commit("Pencil", 1);
        elapsed = TimeSpan.FromMilliseconds(1200);
        await Commit("Brush", 2);

        undo.CurrentIndex.ShouldBe(2);
        undo.RedoCount.ShouldBe(0);
        undo.History.Select(entry => entry.Label).ShouldBe(new[] { "Pencil", "Brush" });
        var first = undo.History[0];
        var second = undo.History[1];
        UndoHistoryEntry.FormatElapsed(first.Elapsed, CultureInfo.InvariantCulture).ShouldBe("100ms");
        UndoHistoryEntry.FormatElapsed(second.Elapsed, CultureInfo.InvariantCulture).ShouldBe("1.2s");
        first.State.ShouldBe(UndoHistoryState.Applied);
        second.State.ShouldBe(UndoHistoryState.Current);

        undo.Undo().ShouldHaveSingleItem();
        first.State.ShouldBe(UndoHistoryState.Current);
        second.State.ShouldBe(UndoHistoryState.Undone);
        undo.Undo().ShouldHaveSingleItem();
        undo.CurrentIndex.ShouldBe(0);
        undo.RedoCount.ShouldBe(2);
        foreach (var row in undo.History) row.State.ShouldBe(UndoHistoryState.Undone);

        undo.Redo().ShouldHaveSingleItem();
        undo.Redo().ShouldHaveSingleItem();
        undo.Redo().ShouldBeEmpty();
        undo.CurrentIndex.ShouldBe(2);
        undo.RedoCount.ShouldBe(0);
        undo.History[0].ShouldBeSameAs(first);
        undo.History[1].ShouldBeSameAs(second);
        first.Elapsed.ShouldBe(TimeSpan.FromMilliseconds(100));
        second.Elapsed.ShouldBe(TimeSpan.FromMilliseconds(1200));
        second.State.ShouldBe(UndoHistoryState.Current);

        async Task Commit(string label, int x)
        {
            undo.SaveTile(x, 1);
            world.Tiles[x, 1].Wall = 1;
            await undo.SaveUndoAsync(label);
        }
    }

    [Test]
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

        undo.CurrentIndex.ShouldBe(strokeCount);
        for (int stroke = strokeCount; stroke > 0; stroke--)
        {
            (await undo.UndoAsync(world)).ShouldHaveSingleItem();
            ((int)world.Tiles[1, 1].Wall).ShouldBe(stroke - 1);
        }

        for (int stroke = 1; stroke <= strokeCount; stroke++)
        {
            (await undo.RedoAsync(world)).ShouldHaveSingleItem();
            ((int)world.Tiles[1, 1].Wall).ShouldBe(stroke);
        }
    }

    [Test]
    public async Task EmptyCommitKeepsRedoBranchAndNewEditReplacesIt()
    {
        var world = TestWorldFactory.CreateSmallWorld();
        using var undo = new UndoManager(world, null, () => { });
        undo.SaveTile(1, 1);
        world.Tiles[1, 1].Wall = 1;
        await undo.SaveUndoAsync("Pencil");

        undo.Undo().ShouldHaveSingleItem();
        await undo.SaveUndoAsync("Empty brush");
        undo.History.ShouldHaveSingleItem().Label.ShouldBe("Pencil");
        undo.RedoCount.ShouldBe(1);

        undo.SaveTile(2, 1);
        world.Tiles[2, 1].Wall = 1;
        await ((IUndoManager)undo).SaveUndoAsync("Fill");
        undo.History.ShouldHaveSingleItem().Label.ShouldBe("Fill");
        undo.RedoCount.ShouldBe(0);
        undo.Redo().ShouldBeEmpty();

        undo.ClearHistory();
        undo.History.ShouldBeEmpty();
        undo.HasHistory.ShouldBeFalse();
        undo.CurrentIndex.ShouldBe(0);
        undo.RedoCount.ShouldBe(0);
    }

    [Test]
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
                vm.CurrentWorld.Tiles[2, 1].Wall.ShouldBe((ushort)1);

                await Dispatcher.Yield(DispatcherPriority.DataBind);
                view.HistoryItems.Items.Cast<UndoHistoryEntry>().Select(row => row.Label).ShouldBe(new[] { TEdit.Properties.Language.menu_edit_paste, TEdit.Properties.Language.history_edit });

                vm.CurrentWorld = TestWorldFactory.CreateSmallWorld();
                await Dispatcher.Yield(DispatcherPriority.DataBind);
                vm.UndoManager.History.ShouldBeEmpty();
                view.HistoryItems.Items.Count.ShouldBe(0);
            }
            finally
            {
                vm.CurrentWorld = null!;
            }
        }).Task.Unwrap();
    }

    [Test]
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
                vm.UndoManager.CurrentIndex.ShouldBe(1);
                world.Tiles[1, 1].Wall.ShouldBe((ushort)1);
                vm.UndoManager.RedoCount.ShouldBe(2);

                await Navigate(view.StartHistoryButton);
                vm.UndoManager.CurrentIndex.ShouldBe(0);
                world.Tiles[1, 1].Wall.ShouldBe((ushort)0);

                await Navigate(entries.Single(row => Equals(row.CommandParameter, 3)));
                vm.UndoManager.CurrentIndex.ShouldBe(3);
                world.Tiles[1, 1].Wall.ShouldBe((ushort)3);
                vm.UndoManager.History.Count.ShouldBe(3);

                async Task Navigate(Button button)
                {
                    button.Command.ShouldBeSameAs(vm.NavigateUndoHistoryCommand);
                    await vm.NavigateUndoHistoryCommand.Execute(button.CommandParameter.ShouldBeOfType<int>()).ToTask();
                }
            }
            finally
            {
                vm.CurrentWorld = null!;
            }
        }).Task.Unwrap().WaitAsync(TimeSpan.FromSeconds(15));
    }

    [Test]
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
                vm.UndoManager.History.ShouldHaveSingleItem();
                vm.HasUnsavedUserChanges.ShouldBeFalse();
                vm.UndoManager.CurrentEditIndex.ShouldBe(0);
                var selectedArea = vm.Selection.SelectionArea;

                await Edit(1);
                await vm.DeselectCommand.Execute().ToTask();
                vm.ClearSelection();
                await Edit(2);
                vm.UndoManager.CurrentIndex.ShouldBe(4);
                vm.UndoManager.CurrentEditIndex.ShouldBe(2);
                vm.Selection.IsActive.ShouldBeFalse();

                await vm.NavigateUndoHistoryCommand.Execute(1).ToTask();
                world.Tiles[1, 1].Wall.ShouldBe((ushort)0);
                vm.Selection.IsActive.ShouldBeTrue();
                vm.Selection.SelectionArea.ShouldBe(selectedArea);
                vm.HasUnsavedUserChanges.ShouldBeFalse();

                await vm.NavigateUndoHistoryCommand.Execute(4).ToTask();
                world.Tiles[1, 1].Wall.ShouldBe((ushort)2);
                vm.Selection.IsActive.ShouldBeFalse();

                await vm.NavigateUndoHistoryCommand.Execute(1).ToTask();
                vm.ClearSelection();
                await Edit(3);
                await vm.NavigateUndoHistoryCommand.Execute(0).ToTask();
                await vm.NavigateUndoHistoryCommand.Execute(3).ToTask();
                world.Tiles[1, 1].Wall.ShouldBe((ushort)3);
                vm.Selection.IsActive.ShouldBeFalse();
                vm.UndoManager.History.Count.ShouldBe(3);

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
