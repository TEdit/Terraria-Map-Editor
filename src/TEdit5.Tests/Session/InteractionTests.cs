using TEdit.Editor;
using TEdit.Editor.Clipboard;
using TEdit.Editor.Interaction;
using TEdit.Editor.Session;
using TEdit.Editor.Undo;
using TEdit.Geometry;
using TEdit.Terraria;

namespace TEdit5.Tests.Session;

public class InteractionTests
{
    private static EditorSession Create(Func<long>? clock = null, Random? random = null)
    {
        var world = new World(32, 40, nameof(InteractionTests), 42)
        {
            Version = WorldConfiguration.CompatibleVersion,
            Tiles = new Tile[40, 32]
        };
        var picker = new TilePicker { TileStyleActive = false, WallStyleActive = true, Wall = 2 };
        var brush = new BrushSettings { Shape = BrushShape.Square, Width = 3, Height = 3 };
        return new(world, new(), new TemporaryUndoStorage(), picker, brush: brush,
            tools: new(picker, brush) { TickCount = clock ?? (() => 0), Random = random ?? new Random(42) });
    }

    private sealed class LastOffset : Random
    {
        public int Calls { get; private set; }
        public override int Next(int minValue, int maxValue)
        {
            Calls++;
            return maxValue - 1;
        }
    }

    [Test]
    public void AToolCannotDragAcrossWorldsOrLoseThePreviousUndo()
    {
        using var first = Create();
        using var second = Create();
        var pencil = new PencilTool();
        pencil.Start(first, new(new(4, 4), true, false));
        pencil.Drag(second, new(new(8, 4), true, false));
        pencil.Start(second, new(new(9, 4), true, false));
        pencil.Finish();
        first.World.Tiles[8, 4].Wall.ShouldBe((ushort)0);
        first.ReplayHistory(0).ShouldBe(1);
        second.ReplayHistory(0).ShouldBe(1);
    }

    [Test]
    public void RoutingPreferencesKeepTheExistingJsonFields()
    {
        var saved = new TEdit.Configuration.WireRoutingPreferences(true, WireRoutingMode.Miter45, false);
        var json = System.Text.Json.JsonSerializer.Serialize(saved);
        json.ShouldNotContain("ValidMode");
        System.Text.Json.JsonSerializer.Deserialize<TEdit.Configuration.WireRoutingPreferences>(json).ShouldBe(saved);
    }

    [Test]
    public void SprayUsesInjectedTimeAndRandomOffsets()
    {
        long now = 100;
        var random = new LastOffset();
        using var session = Create(() => now, random);
        session.Brush.IsSpray = true;
        session.Brush.SprayDensity = 1;
        session.Brush.SprayTickMs = 20;
        var brush = new BrushTool();
        var offsets = new List<Vector2Int32>();
        session.Brush.StampOffsets(new(8, 8), offsets);
        brush.Start(session, new(new(8, 8), true, false));
        session.World.Tiles[offsets[^1].X, offsets[^1].Y].Wall.ShouldBe((ushort)2);
        now += 19;
        brush.Drag(session, new(new(10, 8), true, false));
        random.Calls.ShouldBe(1);
        now++;
        brush.Drag(session, new(new(18, 8), true, false));
        random.Calls.ShouldBe(2);
        brush.Finish();
        session.ReplayHistory(0).ShouldBe(2);
    }

    [Test]
    public void RouteSettingsAreIndependentAndChainOnlyForTheActiveTool()
    {
        using var session = Create();
        var pencil = new PencilTool();
        session.Tools.PencilRouting = new(true, WireRoutingMode.Elbow90, false);
        pencil.Start(session, new(new(4, 4), true, false));
        pencil.Finish();
        session.Tools.RouteAnchor.ShouldBe(new Vector2Int32(4, 4));
        pencil.Start(session, new(new(8, 7), true, false));
        pencil.Finish();
        session.World.Tiles[8, 4].Wall.ShouldBe((ushort)2);
        session.Tools.Select(new BrushTool());
        session.Tools.RouteAnchor.ShouldBeNull();
        session.Tools.IsRouting.ShouldBeFalse();
        session.Tools.Select(pencil);
        session.Tools.IsRouting.ShouldBeTrue();
    }

    [Test]
    public async Task PasteClipsItsNotificationAndCommitsOneUndoEntry()
    {
        using var session = Create();
        var buffer = new ClipboardBuffer(new(2, 2));
        buffer.Tiles[0, 0].Wall = 3;
        var paste = new PasteState(session, buffer, new(), new(39, 31));
        var regions = new List<(int, int, int, int)>();
        session.TilesChanged += (x, y, h, w) => regions.Add((x, y, h, w));
        using (session.EnterMutation())
            (await paste.CommitAsync()).ShouldBeFalse();
        regions.ShouldBeEmpty();
        (await paste.CommitAsync()).ShouldBeTrue();
        regions.ShouldHaveSingleItem().ShouldBe((39, 31, 1, 1));
        session.World.Tiles[39, 31].Wall.ShouldBe((ushort)3);
        session.UndoManager.History.ShouldHaveSingleItem();
        session.ReplayHistory(0);
        session.World.Tiles[39, 31].Wall.ShouldBe((ushort)0);
    }
}
