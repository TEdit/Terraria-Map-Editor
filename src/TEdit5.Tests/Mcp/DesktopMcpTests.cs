using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ModelContextProtocol.Client;
using TEdit.Mcp;
using TEdit.Mcp.Scripting;
using TEdit.Terraria;
using TEdit5.Services;
using TEdit5.ViewModels;

namespace TEdit5.Tests.Mcp;

public class DesktopMcpTests
{
    private static MainWindowViewModel CreateEditor()
    {
        var tools = new ToolSelectionViewModel([]);
        var model = new MainWindowViewModel(new DocumentService(), tools);
        var world = new World(100, 100, nameof(DesktopMcpTests))
        {
            Tiles = new Tile[100, 100], Version = WorldConfiguration.CompatibleVersion
        };
        model.ReplaceDocument(new DocumentViewModel(world, tools, tools.TilePicker));
        return model;
    }

    [AvaloniaFact]
    public async Task DrawingChecksRevisionOperationUndoAndCancellation()
    {
        using var model = CreateEditor();
        var doc = model.SelectedDocument!;
        var editor = new McpEditor(model);
        var host = new DrawingHost(editor, Dispatcher.UIThread);
        var revision = editor.WorldOperations.Revision!.Value;
        var line = new TEdit.Scripting.Api.DrawingSpec("line", 12, 10, 22, 10, false, 1, "tile", 1, false, -1);
        using (doc.TryBeginOperation(nameof(DesktopMcpTests)))
            Assert.Equal("busy", (await host.Run(line, revision, default))!.ErrorCode);
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.Equal("canceled", (await host.Run(line, revision, stop.Token))!.Status);
        Assert.Empty(doc.UndoManager.History);
        var result = await host.Run(line, revision, default);
        Assert.Equal("succeeded", result!.Status);
        Assert.Equal(11, result.ChangedTiles);
        Assert.Single(doc.UndoManager.History);
        Assert.True(doc.IsModified);
        Assert.Null(doc.Operation);
        Assert.Equal("stale_world", (await host.Run(line, revision, default))!.ErrorCode);
        var beforeUndo = editor.WorldOperations.Revision!.Value;
        doc.NavigateHistory(0);
        Assert.False(doc.World.Tiles[12, 10].IsActive);
        Assert.Equal("stale_world", (await host.Run(line, beforeUndo, default))!.ErrorCode);
        var latest = editor.WorldOperations.Revision!.Value;
        var sprite = new TEdit.Scripting.Api.DrawingSpec("sprite", 5, 5, 5, 5, true, 1, "tile", 337, false, -1);
        var placement = await host.Run(sprite, latest, default);
        Assert.Equal("succeeded", placement!.Status);
        Assert.Equal(6, placement.ChangedTiles);
        Assert.Equal(337, doc.World.Tiles[6, 7].Type);
        editor.Detach();
    }

    [AvaloniaFact]
    public async Task FloatingPasteExposesCommittedTilesUntilAcceptedAndKeepsMutationsBlocked()
    {
        using var model = CreateEditor();
        var editor = new McpEditor(model);
        var source = new InspectionSource(editor, Dispatcher.UIThread);
        var document = model.SelectedDocument!;
        var buffer = new TEdit.Editor.Clipboard.ClipboardBuffer(new(1, 1));
        buffer.Tiles[0, 0] = new Tile { IsActive = true, Type = 1 };
        document.SelectedSchematic = buffer;
        var revision = editor.WorldOperations.Revision!.Value;
        document.StartPaste();
        var paste = document.Paste!;
        paste.X = 4;
        paste.Y = 5;
        async Task<bool> ReadTile()
        {
            var result = await source.Read((world, _) => world.Tiles[4, 5].IsActive, default);
            Assert.Null(result.ErrorCode);
            return result.ToProtocol().StructuredContent!.Value.GetProperty("data").GetProperty("snapshot").GetBoolean();
        }

        Assert.False(await ReadTile());
        Assert.Equal(revision, editor.WorldOperations.Revision);
        var drawing = new DrawingHost(editor, Dispatcher.UIThread);
        var spec = new TEdit.Scripting.Api.DrawingSpec("line", 4, 5, 6, 5, false, 1, "tile", 1, false, -1);
        Assert.Equal("busy", (await drawing.Run(spec, revision, default))!.ErrorCode);
        Assert.Equal("busy", (await source.LoadWorld("unused.wld", default)).ErrorCode);
        using (document.TryBeginOperation("edit"))
            Assert.Equal("busy", (await source.Read((_, _) => true, default)).ErrorCode);
        Assert.Same(paste, document.Paste);
        Assert.Empty(document.UndoManager.History);
        await paste.AcceptAsync();
        Assert.True(await ReadTile());
        Assert.NotEqual(revision, editor.WorldOperations.Revision);
        editor.Detach();
    }

    [AvaloniaFact]
    public async Task InspectOnlyDisallowsChangesAndMapsAreBounded()
    {
        using var model = CreateEditor();
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            await using var host = new McpServerService(model, folder.FullName);
            var editor = new McpEditor(model);
            var source = new InspectionSource(editor, Dispatcher.UIThread);
            var map = new MapViewTools(host, source);
            var doc = model.SelectedDocument!;
            var camera = new { zoom = 8, centerX = 18, centerY = 19 };
            doc.GetMapView = () => camera;
            doc.CaptureMapRegionAsync = (rect, scale, ct) =>
            {
                Assert.NotNull(doc.Operation);
                Assert.Equal(8, scale);
                Assert.Equal(2, rect.Width);
                return Task.FromResult<byte[]?>([137, 80, 78, 71]);
            };
            Assert.Equal(HostState.Disabled, host.State);
            Assert.Empty(folder.GetFiles());
            Assert.True((await map.SetView(2, 2, 3, default)).IsError);
            Assert.True((await map.SetOption("grid", false, default)).IsError);
            Assert.True((await map.CaptureRegion(0, 0, 500, 10, default)).IsError);
            var image = await map.CaptureRegion(0, 0, 2, 2, default);
            Assert.IsType<ModelContextProtocol.Protocol.ImageContentBlock>(Assert.Single(image.Content));
            Assert.Null(doc.Operation);
            doc.MarkModified();
            Assert.Equal("unsaved_changes", (await source.LoadWorld("unused.wld", default)).ErrorCode);
            editor.Detach();
        }
        finally { folder.Delete(true); }
    }

    [AvaloniaFact]
    public async Task CancelingAnUnattendedLoadDoesNotReplaceTheActiveDocument()
    {
        using var model = CreateEditor();
        var current = model.SelectedDocument;
        var editor = new McpEditor(model);
        var source = new InspectionSource(editor, Dispatcher.UIThread);
        using var stop = new CancellationTokenSource();
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var generator = new TEdit5.ViewModels.WorldPanels.NewWorldViewModel();
            generator.Draft.TilesWide = 200;
            generator.Draft.TilesHigh = 450;
            generator.Draft.GroundLevel = 100;
            generator.Draft.RockLevel = 190;
            generator.Draft.GenerateCaves = generator.Draft.GenerateUnderworld = false;
            var candidate = await generator.CreateAsync(null, TestContext.Current.CancellationToken);
            var path = Path.Combine(folder.FullName, "candidate.wld");
            await World.SaveAsync(candidate, path);
            model.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(model.IsIdle) && !model.IsIdle) stop.Cancel();
            };
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => source.LoadWorld(path, stop.Token));
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (!model.IsIdle) await Task.Delay(10, timeout.Token);
            Assert.Same(current, model.SelectedDocument);
        }
        finally
        {
            editor.Detach();
            folder.Delete(true);
        }
    }

    [AvaloniaFact]
    public async Task TemporaryProfileCanReadDrawAndBeRevoked()
    {
        using var model = CreateEditor();
        var folder = Directory.CreateTempSubdirectory();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            await using var service = new McpServerService(model, folder.FullName);
            using var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            await service.ApplyAsync(new(true, port));
            Assert.Equal(HostState.Running, service.State);
            var key = service.Profiles.Issue("integration");
            var profile = Guid.ParseExact(key[..32], "N");
            await using (var read = await AgentBridge.ConnectAsync(service.Endpoint, profile, folder.FullName, timeout.Token))
            {
                var tools = await read.ListToolsAsync(cancellationToken: timeout.Token);
                Assert.Contains(tools, t => t.Name == "get_world_info");
                Assert.DoesNotContain(tools, t => t.Name is "execute_script" or "draw_line");
            }
            var previous = service.Endpoint;
            await service.ApplyAsync(new(true, port, AllowEdits: true));
            Assert.NotEqual(previous, service.Endpoint);
            Assert.Equal(profile, service.Profiles.Authenticate(key));
            await using var client = await AgentBridge.ConnectAsync(service.Endpoint, profile, folder.FullName, timeout.Token);
            var listed = await client.ListToolsAsync(cancellationToken: timeout.Token);
            Assert.Contains(listed, t => t.Name == "draw_line");
            Assert.DoesNotContain(listed, t => t.Name == "execute_script");
            async Task<JsonElement> Call(string name, Dictionary<string, object?>? args = null)
            {
                var result = await client.CallToolAsync(name, args, cancellationToken: timeout.Token);
                return result.StructuredContent!.Value.GetProperty("data");
            }
            var doc = model.SelectedDocument!;
            var layers = doc.Layers;
            layers.ShowTextures = false;
            layers.ShowWorldBorder = true;
            async Task Toggle(string option, bool value)
            {
                var reply = await Call("set_map_view_option", new() { ["option"] = option, ["enabled"] = value });
                Assert.Equal(value, reply.GetProperty("snapshot").GetProperty("enabled").GetBoolean());
            }
            await Toggle("textures", true);
            await Toggle("worldBorder", false);
            await Toggle("grid", false);
            await Toggle("redWires", false);
            await Toggle("glowMasks", false);
            await Toggle("buffRadii", true);
            Assert.True(layers.ShowTextures);
            Assert.False(layers.ShowWorldBorder);
            Assert.False(layers.ShowGrid);
            Assert.False(layers.ShowRedWires);
            layers.ShowBlueWires = false;
            layers.BackgroundScaleZoom = 4;
            EditorPreferences Reload() => JsonSerializer.Deserialize<EditorPreferences>(
                JsonSerializer.Serialize(model.Preferences))!;
            var saved = Reload().Layers;
            Assert.False(saved.ShowTextures);
            Assert.True(saved.ShowWorldBorder);
            Assert.True(saved.ShowGrid);
            Assert.True(saved.ShowRedWires);
            Assert.False(saved.ShowBlueWires);
            Assert.Equal(4, saved.BackgroundScaleZoom);
            Assert.False(saved.ShowGlowMasks);
            Assert.True(saved.ShowBuffRadii);
            layers.ShowTextures = false;
            layers.ShowTextures = true;
            Assert.True(Reload().Layers.ShowTextures);
            Assert.False(doc.IsModified);
            var status = await Call("get_status");
            var world = status.GetProperty("world");
            Dictionary<string, object?> args = new()
            {
                ["instanceId"] = service.Instance, ["requestId"] = status.GetProperty("nextRequestId").GetGuid(),
                ["worldId"] = world.GetProperty("worldId").GetGuid(), ["worldRevision"] = world.GetProperty("revision").GetInt64(),
                ["x"] = 2, ["y"] = 3, ["endX"] = 4, ["endY"] = 3, ["layer"] = "tile", ["material"] = 1,
                ["thickness"] = 1, ["selectionOnly"] = false, ["matchId"] = -1
            };
            var id = (await Call("draw_line", args)).GetProperty("id").GetGuid();
            Assert.Equal(id, (await Call("draw_line", args)).GetProperty("id").GetGuid());
            var op = await Call("get_operation", new() { ["operationId"] = id });
            while (op.GetProperty("status").GetString() == "running")
                op = await Call("get_operation", new() { ["operationId"] = id });
            Assert.Equal("succeeded", op.GetProperty("status").GetString());
            Assert.Equal(3, op.GetProperty("changedTiles").GetInt32());
            Assert.Single(model.SelectedDocument!.UndoManager.History);
            await service.RevokeAsync(profile);
            Assert.Null(service.Profiles.Authenticate(key));
            await service.ApplyAsync(new());
            Assert.False(File.Exists(Path.Combine(folder.FullName, "endpoint.json")));
        }
        finally { folder.Delete(true); }
    }

    [AvaloniaTheory]
    [InlineData("javascript")]
    [InlineData("lua")]
    public async Task ScriptWorkerChangesStayInSingleDocument(string language)
    {
        using var model = CreateEditor();
        var editor = new McpEditor(model);
        var exe = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "TEdit5.exe" : "TEdit5");
        var host = new ScriptHost(editor, Dispatcher.UIThread, exe);
        var script = new ScriptInput(language, "draw.fillRegion(5,6,7,8,'tile',1,false,-1)\ndraw.placeSprite(15,15,337,0,false)\nlog.print(tile.getTileType(5,6))\nworld.set('hardMode', true)");
        var outcome = await host.Run(script, editor.WorldOperations.Revision!.Value, default);
        Assert.NotNull(outcome);
        Assert.True(outcome.Status == "succeeded", outcome.ErrorCode);
        Assert.Equal(15, outcome.ChangedTiles);
        Assert.Equal("1", Assert.Single(outcome.Script!.Log));
        var doc = model.SelectedDocument!;
        Assert.Equal(337, doc.World.Tiles[16, 17].Type);
        Assert.Single(doc.UndoManager.History);
        doc.NavigateHistory(0);
        Assert.False(doc.World.Tiles[16, 17].IsActive);
        Assert.False(doc.World.Tiles[5, 6].IsActive);
        Assert.True(doc.World.HardMode);
        Assert.True(doc.IsModified);
        editor.Detach();
    }
}
