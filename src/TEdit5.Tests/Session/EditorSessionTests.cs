using TEdit.Editor.Session;
using TEdit.Editor.Undo;
using TEdit.Scripting.Execution;
using TEdit.Terraria;

namespace TEdit5.Tests.Session;

public class EditorSessionTests
{
    private static EditorSession Create() => new(new World(32, 40, nameof(EditorSessionTests), 42)
    {
        Version = WorldConfiguration.CompatibleVersion,
        Tiles = new Tile[40, 32]
    }, new WorldOperationCoordinator(), new TemporaryUndoStorage());

    [Test]
    public void PaintUndoAndRedoTrackIndependentSavePointsWithoutAWindow()
    {
        using var session = Create();
        var changes = new List<(int, int, int, int)>();
        session.TilesChanged += (x, y, h, w) => changes.Add((x, y, h, w));
        session.IsModified.ShouldBeFalse();
        session.NeedsAutosave.ShouldBeFalse();
        using (session.EnterMutation())
        {
            session.TilePicker.TileStyleActive = false;
            session.TilePicker.WallStyleActive = true;
            session.TilePicker.Wall = 2;
            session.WorldEditor.BeginOperation();
            session.WorldEditor.FillSolid([new(4, 5)]);
            session.UndoManager.SaveUndo();
        }
        session.World.Tiles[4, 5].Wall.ShouldBe((ushort)2);
        session.IsModified.ShouldBeTrue();
        session.NeedsAutosave.ShouldBeTrue();
        session.MarkAutosaved();
        session.NeedsAutosave.ShouldBeFalse();
        session.IsModified.ShouldBeTrue();
        session.ReplayHistory(0).ShouldBe(1);
        session.World.Tiles[4, 5].Wall.ShouldBe((ushort)0);
        session.IsModified.ShouldBeFalse();
        session.NeedsAutosave.ShouldBeTrue();
        session.ReplayHistory(1).ShouldBe(1);
        session.IsModified.ShouldBeTrue();
        session.NeedsAutosave.ShouldBeFalse();
        changes.ShouldBe(Enumerable.Repeat((4, 5, 1, 1), 3));
        session.OriginalBackupPath = "edited.wld.bak";
        session.MarkSaved("edited.wld");
        session.FilePath.ShouldBe("edited.wld");
        session.OriginalBackupPath.ShouldBeNull();
        session.IsModified.ShouldBeFalse();
        session.ReplayHistory(0);
        session.IsModified.ShouldBeTrue();
        session.ReplayHistory(1);
        session.IsModified.ShouldBeFalse();
    }

    [Test]
    public void ClearingHistoryRefusesAnUncommittedStroke()
    {
        using var session = Create();
        session.UndoManager.SaveTile(4, 5);
        session.World.Tiles[4, 5].Wall = 2;
        Should.Throw<InvalidOperationException>(() => session.UndoManager.ClearHistory());
        session.UndoManager.SaveUndo();
        session.IsModified.ShouldBeTrue();
        session.NeedsAutosave.ShouldBeTrue();
        session.ReplayHistory(0).ShouldBe(1);
        session.World.Tiles[4, 5].Wall.ShouldBe((ushort)0);
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, true)]
    public void ClearingHistoryPreservesSavePoints(bool saved, bool autosaved)
    {
        using var session = Create();
        var undo = session.UndoManager;
        undo.SaveTile(4, 5);
        session.World.Tiles[4, 5].Wall = 2;
        undo.SaveUndo();
        if (saved) session.MarkSaved("edited.wld");
        if (autosaved) session.MarkAutosaved();

        session.Operations.TryAcquire(false, null, out var read).ShouldBe(OperationRejection.None);
        using (read)
        using (read!.Enter())
            Should.Throw<InvalidOperationException>(() => undo.ClearHistory());
        undo.CurrentIndex.ShouldBe(1);
        session.ReplayHistory(0).ShouldBe(1);
        session.ReplayHistory(1).ShouldBe(1);

        undo.ClearHistory();
        undo.History.ShouldBeEmpty();
        session.World.Tiles[4, 5].Wall.ShouldBe((ushort)2);
        session.IsModified.ShouldBe(!saved);
        session.NeedsAutosave.ShouldBe(!autosaved);
    }

    [Test]
    public void ReadLeaseCannotBeUpgradedAndAnOwnedEditCanReenter()
    {
        using var session = Create();
        var gate = session.Operations;
        gate.TryAcquire(false, null, out var read).ShouldBe(OperationRejection.None);
        using (read)
        using (read!.Enter())
        {
            Should.Throw<InvalidOperationException>(() => session.MarkModified());
            Should.Throw<InvalidOperationException>(() => session.FilePath = "changed.wld");
            Should.Throw<InvalidOperationException>(() => session.Selection.IsActive = true);
            Should.Throw<InvalidOperationException>(() => session.World.Title = "another world");
            session.Selection.IsActive.ShouldBeFalse();
            session.World.Title.ShouldBe(nameof(EditorSessionTests));
            session.FilePath.ShouldBeNull();
            session.IsModified.ShouldBeFalse();
        }
        using (var edit = session.EnterMutation())
        {
            session.MarkModified();
            gate.CanMutate.ShouldBeTrue();
            gate.TryAcquire(false, null, out _).ShouldBe(OperationRejection.Busy);
        }
        gate.IsBusy.ShouldBeFalse();
    }

    [Test]
    public void CopyFiltersTheSelectionAndDeleteUndoesAsOneEdit()
    {
        using var session = Create();
        using var edit = session.EnterMutation();
        session.Selection.SetRectangle(new(4, 5), new(5, 5));
        session.World.Tiles[4, 5].Wall = 1;
        session.World.Tiles[5, 5].Wall = 2;
        var copy = session.CopySelection(session.Selection.SelectionArea,
            new(id => id == 1, _ => false, _ => false, (_, _, _) => false));
        copy.Tiles[0, 0].Wall.ShouldBe((ushort)0);
        copy.Tiles[1, 0].Wall.ShouldBe((ushort)2);
        session.DeleteSelection("Cut");
        session.World.Tiles[4, 5].Wall.ShouldBe((ushort)0);
        session.UndoManager.History.ShouldHaveSingleItem().Label.ShouldBe("Cut");
        session.ReplayHistory(0).ShouldBe(2);
        session.World.Tiles[4, 5].Wall.ShouldBe((ushort)1);
        session.World.Tiles[5, 5].Wall.ShouldBe((ushort)2);
    }
}
