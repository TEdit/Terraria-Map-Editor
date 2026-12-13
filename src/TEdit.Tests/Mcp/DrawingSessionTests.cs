using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reactive.Threading.Tasks;
using System.Text.Json;
using System.Windows.Threading;
using ModelContextProtocol.Client;
using TEdit.Configuration;
using TEdit.Editor;
using TEdit.Mcp;
using TEdit.Render;
using TEdit.Scripting.Api;
using TEdit.Scripting.Engine;
using TEdit.Scripting.Execution;
using TEdit.Terraria;
using TEdit.Tests.Scripting;
using TEdit.ViewModel;
using Shouldly;

namespace TEdit.Tests.Mcp;

[NotInParallel]
public class DrawingSessionTests
{
    [Test]
    public void FreshDefaultsAndSavedPermissionsArePreserved()
    {
        var fresh = JsonSerializer.Deserialize<UserSettings>("{}")!.McpServer;
        fresh.Enabled.ShouldBeFalse();
        fresh.AllowEdits.ShouldBeTrue();
        fresh.AllowScripts.ShouldBeFalse();
        var legacy = JsonSerializer.Deserialize<UserSettings>("""{"McpServer":{"Enabled":true,"Port":48190}}""")!.McpServer;
        legacy.Enabled.ShouldBeTrue();
        legacy.AllowEdits.ShouldBeFalse();

        var readOnly = new UserSettings { McpServer = fresh with { Enabled = true, AllowEdits = false } };
        var saved = JsonSerializer.Serialize(readOnly);
        JsonSerializer.Deserialize<UserSettings>(saved)!.McpServer.ShouldBe(readOnly.McpServer);
    }

    private static Dictionary<string, object?> Region(int x, int y, int ex, int ey, string layer, int material) =>
        new() { ["x"] = x, ["y"] = y, ["endX"] = ex, ["endY"] = ey, ["layer"] = layer,
            ["material"] = material, ["selectionOnly"] = false, ["matchId"] = -1 };

    [Test]
    public async Task TypedToolsMatchSidebarEnginesAndPreserveFramesEntitiesAndUndo()
    {
        await using var s = new McpEditorSession();
        await s.Open();
        s.World.Tiles[28, 40].BrickStyle = BrickStyle.SlopeTopRight;
        await s.Ui.InvokeAsync(() =>
        {
            s.Vm.TilePicker.IsEraser = true;
            s.Vm.Selection.SetRectangle(new(10, 10), new(23, 23));
        });
        var line = Region(30, 40, 28, 40, "tile", 2);
        line["thickness"] = 1;
        await s.Expect("draw_line", line, 3);
        var ellipse = Region(0, 0, 3, 3, "wall", 1);
        ellipse["filled"] = false;
        ellipse["thickness"] = 1;
        await s.Expect("draw_ellipse", ellipse, 8);
        var rectangle = Region(9, 9, 12, 12, "wall", 1);
        rectangle["selectionOnly"] = true;
        rectangle["filled"] = true;
        rectangle["thickness"] = 1;
        await s.Expect("draw_rectangle", rectangle, 9);
        var fill = Region(28, 40, 29, 42, "tile", 1);
        fill["matchId"] = 2;
        await s.Expect("fill_region", fill, 2);
        Dictionary<string, object?> Sprite(int x, int y, int style = 0) =>
            new() { ["x"] = x, ["y"] = y, ["tileId"] = 21, ["style"] = style, ["selectionOnly"] = true };
        await s.Expect("place_sprite", Sprite(23, 23), 0, "outside_selection");
        await s.Expect("place_sprite", Sprite(99, 99), 0, "invalid_bounds");
        await s.Expect("place_sprite", Sprite(20, 20, -1), 0, "unknown_sprite");
        await s.Expect("place_sprite", Sprite(20, 20), 4);
        await s.Expect("place_sprite", Sprite(20, 20), 0, "occupied");
        s.Vm.UndoManager.CurrentIndex.ShouldBe(5);
        s.Vm.UndoManager.History.Select(entry => entry.Label).ShouldBe(new[]
            {
                TEdit.Properties.Language.history_draw_line,
                TEdit.Properties.Language.history_draw_ellipse,
                TEdit.Properties.Language.history_draw_rectangle,
                TEdit.Properties.Language.history_fill_region,
                TEdit.Properties.Language.history_place_sprite,
            });
        s.World.IsAnchor(20, 20).ShouldBeTrue();
        s.World.GetChestAtTile(20, 20, true).ShouldNotBeNull();
        s.World.Tiles[21, 21].U.ShouldBe((short)18);
        s.World.Tiles[21, 21].V.ShouldBe((short)18);
        s.World.Tiles[28, 40].BrickStyle.ShouldBe(BrickStyle.SlopeTopRight);
        foreach (IScriptEngine engine in new IScriptEngine[] { new JintScriptEngine(), new LuaScriptEngine() })
        {
            var copy = ExecutionWorldFixture.Create();
            copy.Tiles[28, 40].BrickStyle = BrickStyle.SlopeTopRight;
            var selection = new Selection();
            selection.SetRectangle(new(10, 10), new(23, 23));
            var context = new ScriptExecutionContext { AccessProfile = ScriptAccessProfile.LocalSidebar };
            using var api = new ScriptApi(copy, new NoOpUndoManager(), selection, context);
            var run = engine.Execute("""
                draw.line(30,40,28,40,1,"tile",2,false,-1)
                draw.ellipse(0,0,3,3,false,1,"wall",1,false,-1)
                draw.rectangle(9,9,12,12,true,1,"wall",1,true,-1)
                draw.fillRegion(28,40,29,42,"tile",1,false,2)
                draw.placeSprite(20,20,21,0,true)
                """, api, context);
            run.Success.ShouldBeTrue(run.Error);
            for (int y = 0; y < copy.TilesHigh; y++)
            for (int x = 0; x < copy.TilesWide; x++)
                s.World.Tiles[x, y].ShouldBe(copy.Tiles[x, y]);
            copy.GetChestAtTile(20, 20, true).ShouldNotBeNull();
        }
        await s.Ui.InvokeAsync(async () =>
        {
            await s.Vm.UndoCommand.Execute().ToTask();
            s.World.Chests.ShouldBeEmpty();
            s.World.GetChestAtTile(20, 20, true).ShouldBeNull();
            s.World.Tiles[21, 21].IsActive.ShouldBeFalse();
            await s.Vm.RedoCommand.Execute().ToTask();
            s.World.Chests.ShouldHaveSingleItem();
            s.World.GetChestAtTile(20, 20, true).ShouldNotBeNull();
            s.World.IsAnchor(20, 20).ShouldBeTrue();
            s.World.Tiles[21, 21].V.ShouldBe((short)18);
        }).Task.Unwrap();
        var path = Path.Combine(s.Temp.FullName, "drawn.wld");
        await World.SaveAsync(s.World, path, incrementRevision: false);
        var (loaded, error) = World.LoadWorld(path);
        error.ShouldBeNull();
        loaded.Tiles[28, 40].BrickStyle.ShouldBe(BrickStyle.SlopeTopRight);
        loaded.Tiles[1, 0].Wall.ShouldBe((ushort)1);
        loaded.Tiles[30, 40].Type.ShouldBe((ushort)2);
        loaded.Tiles[21, 21].U.ShouldBe((short)18);
        loaded.IsAnchor(20, 20).ShouldBeTrue();
        loaded.GetChestAtTile(20, 20, true).ShouldNotBeNull();
    }

    [Test]
    [Arguments(55)]  // sign
    [Arguments(395)] // item frame
    public async Task SpriteUndoAndRedoRestoreAssociatedEntity(int tileId)
    {
        await using var s = new McpEditorSession();
        await s.Open();
        var args = new Dictionary<string, object?> { ["x"] = 22, ["y"] = 23, ["tileId"] = tileId,
            ["style"] = 0, ["selectionOnly"] = false };
        var id = await s.Start("place_sprite", args);
        var op = await s.Finish(id);
        JsonElement.DeepEquals(op, await s.Call(s.Observer, "cancel_operation", new() { ["operationId"] = id })).ShouldBeTrue();
        op.GetProperty("status").GetString().ShouldBe("succeeded");
        await s.Ui.InvokeAsync(async () =>
        {
            object? Entity() => tileId == 55 ? s.World.GetSignAtTile(22, 23, true) : s.World.GetTileEntityAtTile(22, 23, true);
            Entity().ShouldNotBeNull();
            s.Vm.UndoManager.CurrentIndex.ShouldBe(1);
            await s.Vm.UndoCommand.Execute().ToTask();
            (tileId == 55 ? s.World.Signs.Count : s.World.TileEntities.Count).ShouldBe(0);
            Entity().ShouldBeNull();
            s.World.Tiles[22, 23].IsActive.ShouldBeFalse();
            await s.Vm.RedoCommand.Execute().ToTask();
            Entity().ShouldNotBeNull();
            (tileId == 55 ? s.World.Signs.Count : s.World.TileEntities.Count).ShouldBe(1);
            s.World.IsAnchor(22, 23).ShouldBeTrue();
        }).Task.Unwrap();
    }

    [Test]
    public async Task SecondConnectionWithTheSameTokenCanCancelPartialDrawing()
    {
        await using var s = new McpEditorSession();
        await s.Open();
        await s.Ui.InvokeAsync(() =>
        {
            var options = new View.Popups.SettingsWindow(s.Vm, s.Host);
            try
            {
                var panel = (System.Windows.Controls.StackPanel)options.FindName("McpProfilesPanel");
                panel.Visibility.ShouldBe(System.Windows.Visibility.Visible);
                var setup = ((System.Windows.Controls.TextBox)options.FindName("McpSetup")).Text;
                setup.ShouldBe(string.Format(Properties.Language.mcp_setup_prompt, s.Host.Endpoint));
                ((System.Windows.Controls.TextBox)options.FindName("McpName")).Text = "Settings test";
                ((System.Windows.Controls.Button)options.FindName("McpIssue")).RaiseEvent(
                    new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                var credential = ((System.Windows.Controls.TextBox)options.FindName("McpCredential")).Text;
                (credential.StartsWith("Bearer ") && credential.Length == 104).ShouldBeTrue();
                var profile = Guid.ParseExact(credential.Substring(7, 32), "N");
                s.Host.Profiles.Authenticate(credential[7..]).ShouldBe(profile);
                var preview = ((System.Windows.Controls.TextBox)options.FindName("AgentPreview")).Text;
                preview.ShouldContain(profile.ToString("N"), Case.Sensitive);
                preview.ShouldNotContain("Bearer ", Case.Sensitive);
                preview.ShouldNotMatch("[A-F0-9]{64}");
            }
            finally { options.Close(); }
        });
        var paused = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        // Interpose a higher priority dispatcher callback at the first cooperative yield.
        void OnGate()
        {
            if (s.Vm.WorldOperations.ActiveName != "MCP drawing") return;
            s.Ui.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
            {
                paused.TrySetResult();
                release.Wait(TimeSpan.FromSeconds(12));
            }));
        }
        s.Vm.WorldOperations.StateChanged += OnGate;
        var fill = Region(0, 0, 99, 99, "wall", 1);
        Guid id;
        try
        {
            id = await s.Start("fill_region", fill);
            await paused.Task.WaitAsync(s.Deadline.Token);
            var rejection = s.Vm.WorldOperations.TryAcquire(true, null, out var competing);
            using (competing) rejection.ShouldBe(OperationRejection.Busy);
            var args = new Dictionary<string, object?> { ["operationId"] = id };
            await s.Call(s.Observer, "cancel_operation", args);
        }
        finally
        {
            s.Vm.WorldOperations.StateChanged -= OnGate;
            release.Set();
        }
        var op = await s.Finish(id);
        JsonElement.DeepEquals(op, await s.Call(s.Observer, "cancel_operation", new() { ["operationId"] = id })).ShouldBeTrue();
        op.GetProperty("status").GetString().ShouldBe("canceled");
        op.GetProperty("partialChanges").GetBoolean().ShouldBeTrue();
        op.GetProperty("changedTiles").GetInt32().ShouldBe(256);
        (await s.Call(s.Observer, "fill_region", fill)).GetProperty("id").GetGuid().ShouldBe(id);
        await s.Ui.InvokeAsync(async () =>
        {
            s.World.Tiles.Cast<Tile>().Count(t => t.Wall == 1).ShouldBe(256);
            s.Vm.UndoManager.CurrentIndex.ShouldBe(1);
            await s.Vm.UndoCommand.Execute().ToTask();
            s.World.Tiles.Cast<Tile>().ShouldNotContain(t => t.Wall == 1);
        }).Task.Unwrap();
        fill["requestId"] = Guid.CreateVersion7();
        var stale = (await s.Call(s.Writer, "fill_region", fill)).GetProperty("id").GetGuid();
        (await s.Finish(stale)).GetProperty("errorCode").GetString().ShouldBe("stale_world");
        await s.Host.ApplyAsync(s.Host.Preferences with { AllowEdits = false });
        await using var reader = await s.Connect();
        (await reader.ListToolsAsync(cancellationToken: s.Deadline.Token)).ShouldNotContain(t => t.Name == "fill_region");
        // The SDK reports an unknown tool as a protocol error or a tool error, depending on transport.
        try
        {
            var denied = await reader.CallToolAsync("fill_region", fill, cancellationToken: s.Deadline.Token);
            denied.IsError.ShouldBe((bool?)true);
        }
        catch (ModelContextProtocol.McpProtocolException e) { e.Message.ShouldContain("fill_region", Case.Sensitive); }
        using var http = new HttpClient(new HttpClientHandler { UseProxy = false });
        using var baseline = new HttpRequestMessage(HttpMethod.Get, s.Host.Endpoint);
        using var okHost = await http.SendAsync(baseline, HttpCompletionOption.ResponseHeadersRead, s.Deadline.Token);
        okHost.StatusCode.ShouldNotBe(HttpStatusCode.Forbidden);
        foreach (string header in new[] { "Host", "Origin" })
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, s.Host.Endpoint);
            req.Headers.Add(header, header == "Host" ? "example.invalid" : "http://example.invalid");
            using var response = await http.SendAsync(req, s.Deadline.Token);
            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        }
    }
}
