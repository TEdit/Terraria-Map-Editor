using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Avalonia.Threading;
using ModelContextProtocol.Client;
using TEdit.Mcp;
using TEdit.Mcp.Scripting;
using TEdit.Scripting.Execution;
using TEdit.Terraria;
using TEdit5.Editor;
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Scripting;

namespace TEdit5.Tests.Mcp;

public class DesktopMcpTests
{
    private static MainWindowViewModel CreateEditor(params IMouseTool[] mouseTools)
    {
        var tools = new ToolSelectionViewModel(mouseTools);
        var model = new MainWindowViewModel(new DocumentService(), tools);
        var world = new World(100, 100, nameof(DesktopMcpTests))
        {
            Tiles = new Tile[100, 100], Version = WorldConfiguration.CompatibleVersion
        };
        model.ReplaceDocument(new DocumentViewModel(world, tools, tools.TilePicker));
        return model;
    }

    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments("ui")]
    [Arguments("paste")]
    [Arguments("sidebar")]
    [Arguments("mcp")]
    public async Task CompetingEditsRespectTheCurrentOwner(string owner)
    {
        using var model = CreateEditor(new ArrowTool(), new PencilTool());
        var doc = model.SelectedDocument!;
        var editor = new McpEditor(model);
        var operations = editor.WorldOperations;
        var script = new ScriptingViewModel { Document = doc, Code = "tile.setType(0, 0, 2);" };
        doc.SelectedSchematic = new TEdit.Editor.Clipboard.ClipboardBuffer(new(1, 1));
        model.ToolSelection.SelectTool("Pencil");
        var pencil = model.ToolSelection.ActiveTool.ShouldBeOfType<PencilTool>();
        doc.TilePicker.TileStyleActive = true;
        doc.TilePicker.Tile = 1;
        IDisposable? lease = null;
        ScriptingViewModel? sidebar = null;
        Task running = Task.CompletedTask;
        try
        {
            switch (owner)
            {
                case "ui": lease = doc.TryBeginOperation("edit"); break;
                case "paste": doc.StartPaste(); break;
                case "sidebar":
                    sidebar = new ScriptingViewModel
                    {
                        Document = doc, TimeoutSeconds = 10,
                        Code = "tile.setType(0, 0, 2); print('entered'); while (true) {}"
                    };
                    var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    sidebar.PropertyChanged += (_, args) =>
                    {
                        if (args.PropertyName == nameof(sidebar.Output) && sidebar.Output.Contains("entered"))
                            started.TrySetResult();
                    };
                    running = sidebar.RunAsync();
                    await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current!.Execution.CancellationToken);
                    break;
                case "mcp":
                    operations.TryAcquire(true, null, out var edit, "edit").ShouldBe(OperationRejection.None);
                    lease = edit;
                    break;
            }

            var paste = doc.Paste;
            (paste != null).ShouldBe(owner == "paste");
            script.CanRun.ShouldBeFalse();
            await script.RunAsync();
            script.Output.ShouldBe(TEdit.Properties.Language.scripting_busy);
            doc.StartPaste();
            doc.Paste.ShouldBeSameAs(paste);
            pencil.Start(doc.WorldEditor, new(4, 5), true, false);
            pencil.Finish();
            doc.World.Tiles[4, 5].IsActive.ShouldBeFalse();
            operations.TryAcquire(true, null, out var other, "draw").ShouldBe(OperationRejection.Busy);
            other.ShouldBeNull();
            // A floating paste blocks tools but leaves the raw document gate available.
            using var operation = doc.TryBeginOperation("save");
            (operation != null).ShouldBe(owner == "paste");
        }
        finally
        {
            lease?.Dispose();
            doc.Paste?.Cancel();
            sidebar?.Stop();
            await running;
            editor.Detach();
        }
        if (sidebar != null) doc.World.Tiles[0, 0].Type.ShouldBe((ushort)2);
        await Assert.That(script.CanRun).IsTrue();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task DrawingChecksRevisionOperationUndoAndCancellation()
    {
        using var model = CreateEditor();
        var doc = model.SelectedDocument!;
        var editor = new McpEditor(model);
        var host = new DrawingHost(editor);
        var revision = editor.WorldOperations.Revision!.Value;
        var line = new TEdit.Scripting.Api.DrawingSpec("line", 12, 10, 22, 10, false, 1, "tile", 1, false, -1);
        using (doc.TryBeginOperation(nameof(DesktopMcpTests)))
            await Assert.That((await host.Run(line, revision, default))!.ErrorCode).IsEqualTo("busy");
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        await Assert.That((await host.Run(line, revision, stop.Token))!.Status).IsEqualTo("canceled");
        await Assert.That(doc.UndoManager.History).IsEmpty();
        var result = await host.Run(line, revision, default);
        await Assert.That(result!.Status).IsEqualTo("succeeded");
        await Assert.That(result.ChangedTiles).IsEqualTo(11);
        await Assert.That(doc.UndoManager.History).HasSingleItem();
        await Assert.That(doc.IsModified).IsTrue();
        await Assert.That(doc.Operation).IsNull();
        await Assert.That((await host.Run(line, revision, default))!.ErrorCode).IsEqualTo("stale_world");
        var beforeUndo = editor.WorldOperations.Revision!.Value;
        doc.NavigateHistory(0);
        await Assert.That(doc.World.Tiles[12, 10].IsActive).IsFalse();
        await Assert.That((await host.Run(line, beforeUndo, default))!.ErrorCode).IsEqualTo("stale_world");
        var latest = editor.WorldOperations.Revision!.Value;
        var sprite = new TEdit.Scripting.Api.DrawingSpec("sprite", 5, 5, 5, 5, true, 1, "tile", 337, false, -1);
        var placement = await host.Run(sprite, latest, default);
        await Assert.That(placement!.Status).IsEqualTo("succeeded");
        await Assert.That(placement.ChangedTiles).IsEqualTo(6);
        await Assert.That(doc.World.Tiles[6, 7].Type).IsEqualTo(337);
        editor.Detach();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task SavingNeverPicksAFileForTheUser()
    {
        using var model = CreateEditor();
        var doc = model.SelectedDocument!;
        var editor = new McpEditor(model);
        var host = new WorldCommandHost(editor);
        async Task<string?> Run(string command) =>
            (await host.Run(command, editor.WorldOperations.Revision!.Value, default))!.ErrorCode;

        await Assert.That(await Run("save")).IsEqualTo("save_path_required");
        doc.FilePath = "phone.world";
        await Assert.That(await Run("save")).IsEqualTo("save_path_required");
        doc.FilePath = "never-loaded.wld";
        await Assert.That(await Run("save")).IsEqualTo("save_path_required");
        doc.FilePath = "backup.wld";
        doc.OriginalBackupPath = "backup.wld.bak";
        await Assert.That(await Run("save")).IsEqualTo("save_path_required");
        await Assert.That(await Run("undo")).IsEqualTo("nothing_to_undo");
        await Assert.That(await Run("redo")).IsEqualTo("nothing_to_redo");
        await Assert.That(doc.IsModified).IsFalse();
        await Assert.That(doc.Operation).IsNull();
        editor.Detach();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task FloatingPasteExposesCommittedTilesUntilAcceptedAndKeepsMutationsBlocked()
    {
        using var model = CreateEditor();
        var editor = new McpEditor(model);
        var source = new InspectionSource(editor);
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
            result.ErrorCode.ShouldBeNull();
            return result.ToProtocol().StructuredContent!.Value.GetProperty("data").GetProperty("snapshot").GetBoolean();
        }

        await Assert.That(await ReadTile()).IsFalse();
        await Assert.That(editor.WorldOperations.Revision).IsEqualTo(revision);
        var drawing = new DrawingHost(editor);
        var spec = new TEdit.Scripting.Api.DrawingSpec("line", 4, 5, 6, 5, false, 1, "tile", 1, false, -1);
        await Assert.That((await drawing.Run(spec, revision, default))!.ErrorCode).IsEqualTo("busy");
        await Assert.That((await source.LoadWorld("unused.wld", default)).ErrorCode).IsEqualTo("busy");
        using (document.TryBeginOperation("edit"))
            await Assert.That((await source.Read((_, _) => true, default)).ErrorCode).IsEqualTo("busy");
        await Assert.That(document.Paste).IsSameReferenceAs(paste);
        await Assert.That(document.UndoManager.History).IsEmpty();
        await paste.AcceptAsync();
        await Assert.That(await ReadTile()).IsTrue();
        await Assert.That(editor.WorldOperations.Revision).IsNotEqualTo(revision);
        editor.Detach();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task CaptureReturnsBusyUntilTheUserFinishesDrawing()
    {
        using var model = CreateEditor(new ArrowTool(), new PencilTool());
        var doc = model.SelectedDocument!;
        model.ToolSelection.SelectTool("Pencil");
        var pencil = model.ToolSelection.ActiveTool.ShouldBeOfType<PencilTool>();
        doc.TilePicker.TileStyleActive = true;
        doc.TilePicker.Tile = 1;
        var folder = Directory.CreateTempSubdirectory();
        var editor = new McpEditor(model);
        try
        {
            await using var host = new McpServerService(editor, folder.FullName);
            var map = new MapViewTools(host, new InspectionSource(editor));
            int renders = 0;
            doc.CaptureMapRegionAsync = (_, _, _) =>
            {
                renders++;
                return Task.FromResult<byte[]?>([137, 80, 78, 71]);
            };
            pencil.Start(doc.WorldEditor, new(4, 5), true, false);
            await Assert.That((await map.CaptureRegion(0, 0, 2, 2, default)).IsError).IsTrue();
            renders.ShouldBe(0);
            doc.UndoManager.History.ShouldBeEmpty();
            pencil.Drag(doc.WorldEditor, new(5, 5), true, false);
            pencil.Finish();
            doc.UndoManager.History.ShouldHaveSingleItem();
            (await map.CaptureRegion(0, 0, 2, 2, default)).Content.ShouldHaveSingleItem();
            renders.ShouldBe(1);
            doc.UndoManager.Undo();
            doc.World.Tiles[4, 5].IsActive.ShouldBeFalse();
            doc.World.Tiles[5, 5].IsActive.ShouldBeFalse();

            doc.Selection.SetRectangle(new(2, 3), new(5, 6));
            model.ToolSelection.BeginSelectionResize(1, 1);
            model.ToolSelection.ResizeSelection(9, 10);
            await Assert.That((await map.CaptureRegion(0, 0, 2, 2, default)).IsError).IsTrue();
            renders.ShouldBe(1);
            model.ToolSelection.FinishSelectionResize();
            (await map.CaptureRegion(0, 0, 2, 2, default)).Content.ShouldHaveSingleItem();
            renders.ShouldBe(2);
        }
        finally
        {
            editor.Detach();
            folder.Delete(true);
        }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task CaptureKeepsTheReadLeaseAcrossAwaitDuringFloatingPaste()
    {
        using var model = CreateEditor();
        var document = model.SelectedDocument!;
        document.SelectedSchematic = new TEdit.Editor.Clipboard.ClipboardBuffer(new(1, 1));
        document.StartPaste();
        var folder = Directory.CreateTempSubdirectory();
        var editor = new McpEditor(model);
        var release = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await using var host = new McpServerService(new McpEditor(model), folder.FullName);
            var map = new MapViewTools(host, new InspectionSource(editor));
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            document.CaptureMapRegionAsync = (_, _, _) =>
            {
                entered.TrySetResult();
                return release.Task;
            };
            var revision = editor.WorldOperations.Revision;
            var capture = map.CaptureRegion(0, 0, 2, 2, default);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current!.Execution.CancellationToken);
            document.TryBeginOperation("edit").ShouldBeNull();
            document.Session.Operations.IsBusy.ShouldBeTrue();
            release.SetResult([137, 80, 78, 71]);
            (await capture).Content.ShouldHaveSingleItem();
            document.Paste.ShouldNotBeNull();
            document.Session.Operations.IsBusy.ShouldBeFalse();
            editor.WorldOperations.Revision.ShouldBe(revision);
        }
        finally
        {
            release.TrySetResult(null);
            editor.Detach();
            folder.Delete(true);
        }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task InspectOnlyDisallowsChangesAndMapsAreBounded()
    {
        using var model = CreateEditor();
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            await using var host = new McpServerService(new McpEditor(model), folder.FullName);
            var editor = new McpEditor(model);
            var source = new InspectionSource(editor);
            var map = new MapViewTools(host, source);
            var doc = model.SelectedDocument!;
            var camera = new { zoom = 8, centerX = 18, centerY = 19 };
            doc.GetMapView = () => camera;
            doc.CaptureMapRegionAsync = (rect, scale, ct) =>
            {
                doc.Operation.ShouldNotBeNull();
                scale.ShouldBe(8);
                rect.Width.ShouldBe(2);
                return Task.FromResult<byte[]?>([137, 80, 78, 71]);
            };
            await Assert.That(host.State).IsEqualTo(HostState.Disabled);
            await Assert.That(folder.GetFiles()).IsEmpty();
            await Assert.That((await map.SetView(2, 2, 3, default)).IsError).IsTrue();
            await Assert.That((await map.SetOption("grid", false, default)).IsError).IsTrue();
            await Assert.That((await map.CaptureRegion(0, 0, 500, 10, default)).IsError).IsTrue();
            var image = await map.CaptureRegion(0, 0, 2, 2, default);
            image.Content.ShouldHaveSingleItem().ShouldBeOfType<ModelContextProtocol.Protocol.ImageContentBlock>();
            await Assert.That(doc.Operation).IsNull();
            doc.MarkModified();
            await Assert.That((await source.LoadWorld("unused.wld", default)).ErrorCode).IsEqualTo("unsaved_changes");
            editor.Detach();
        }
        finally { folder.Delete(true); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task CancelingAnUnattendedLoadDoesNotReplaceTheActiveDocument()
    {
        using var model = CreateEditor();
        var current = model.SelectedDocument;
        var editor = new McpEditor(model);
        var source = new InspectionSource(editor);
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
            var candidate = await generator.CreateAsync(null, TestContext.Current!.Execution.CancellationToken);
            var path = Path.Combine(folder.FullName, "candidate.wld");
            await World.SaveAsync(candidate, path);
            model.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(model.IsIdle) && !model.IsIdle) stop.Cancel();
            };
            await Assert.That(() => source.LoadWorld(path, stop.Token)).Throws<OperationCanceledException>();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (!model.IsIdle) await Task.Delay(10, timeout.Token);
            await Assert.That(model.SelectedDocument).IsSameReferenceAs(current);
        }
        finally
        {
            editor.Detach();
            folder.Delete(true);
        }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task TemporaryProfileCanReadDrawAndBeRevoked()
    {
        using var model = CreateEditor();
        var folder = Directory.CreateTempSubdirectory();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            await using var service = new McpServerService(new McpEditor(model), folder.FullName);
            using var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            await service.ApplyAsync(new(true, port));
            await Assert.That(service.State).IsEqualTo(HostState.Running);
            var key = service.Profiles.Issue("integration");
            var profile = Guid.ParseExact(key[..32], "N");
            await using (var read = await AgentBridge.ConnectAsync(service.Endpoint, profile, folder.FullName, timeout.Token))
            {
                var tools = await read.ListToolsAsync(cancellationToken: timeout.Token);
                await Assert.That(tools).Contains(t => t.Name == "get_world_info");
                await Assert.That(tools).DoesNotContain(t => t.Name is "execute_script" or "draw_line");
            }
            var previous = service.Endpoint;
            await service.ApplyAsync(new(true, port, AllowEdits: true));
            await Assert.That(service.Endpoint).IsNotEqualTo(previous);
            await Assert.That(service.Profiles.Authenticate(key)).IsEqualTo(profile);
            await using var client = await AgentBridge.ConnectAsync(service.Endpoint, profile, folder.FullName, timeout.Token);
            var listed = await client.ListToolsAsync(cancellationToken: timeout.Token);
            await Assert.That(listed).Contains(t => t.Name == "draw_line");
            await Assert.That(listed).DoesNotContain(t => t.Name == "execute_script");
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
                reply.GetProperty("snapshot").GetProperty("enabled").GetBoolean().ShouldBe(value);
            }
            await Toggle("textures", true);
            await Toggle("worldBorder", false);
            await Toggle("grid", false);
            await Toggle("redWires", false);
            await Toggle("glowMasks", false);
            await Toggle("buffRadii", true);
            await Assert.That(layers.ShowTextures).IsTrue();
            await Assert.That(layers.ShowWorldBorder).IsFalse();
            await Assert.That(layers.ShowGrid).IsFalse();
            await Assert.That(layers.ShowRedWires).IsFalse();
            layers.ShowBlueWires = false;
            layers.BackgroundScaleZoom = 4;
            EditorPreferences Reload() => JsonSerializer.Deserialize<EditorPreferences>(
                JsonSerializer.Serialize(model.Preferences))!;
            var saved = Reload().Layers;
            await Assert.That(saved.ShowTextures).IsFalse();
            await Assert.That(saved.ShowWorldBorder).IsTrue();
            await Assert.That(saved.ShowGrid).IsTrue();
            await Assert.That(saved.ShowRedWires).IsTrue();
            await Assert.That(saved.ShowBlueWires).IsFalse();
            await Assert.That(saved.BackgroundScaleZoom).IsEqualTo(4);
            await Assert.That(saved.ShowGlowMasks).IsFalse();
            await Assert.That(saved.ShowBuffRadii).IsTrue();
            layers.ShowTextures = false;
            layers.ShowTextures = true;
            await Assert.That(Reload().Layers.ShowTextures).IsTrue();
            await Assert.That(doc.IsModified).IsFalse();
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
            await Assert.That((await Call("draw_line", args)).GetProperty("id").GetGuid()).IsEqualTo(id);
            var op = await Call("get_operation", new() { ["operationId"] = id });
            while (op.GetProperty("status").GetString() == "running")
                op = await Call("get_operation", new() { ["operationId"] = id });
            await Assert.That(op.GetProperty("status").GetString()).IsEqualTo("succeeded");
            await Assert.That(op.GetProperty("changedTiles").GetInt32()).IsEqualTo(3);
            await Assert.That(model.SelectedDocument!.UndoManager.History).HasSingleItem();
            await service.RevokeAsync(profile);
            await Assert.That(service.Profiles.Authenticate(key)).IsNull();
            await service.ApplyAsync(new());
            await Assert.That(File.Exists(Path.Combine(folder.FullName, "endpoint.json"))).IsFalse();
        }
        finally { folder.Delete(true); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments("javascript", "let a='x'; for(let i=0;i<26;i++) a=a+a; log.print(a.length)")]
    [Arguments("lua", "local a='x'; for i=1,24 do a=a..a; for j=1,256 do end end")]
    public async Task WorkerMemoryLimitReleasesTheEditor(string language, string source)
    {
        using var model = CreateEditor();
        var editor = new McpEditor(model);
        var host = new ScriptHost(editor, Path.Combine(AppContext.BaseDirectory, editor.ExecutableName));
        var outcome = await host.Run(new ScriptInput(language, source), editor.Revision!.Value, default);
        outcome!.ErrorCode.ShouldBe("memory_limit");
        editor.IsBusy.ShouldBeFalse();
        editor.UndoManager.CurrentIndex.ShouldBe(0);
    }

    [Test]
    public void ProfileSurvivesRestartAndCanBeReadByTheBridge()
    {
        var folder = Directory.CreateTempSubdirectory("tedit-profile-");
        var store = new McpProfiles(folder.FullName);
        try
        {
            store.Load();
            var credential = store.Issue("test");
            var id = store.List().Single().Key;
            store.Close();
            McpProfiles.ReadCredential(folder.FullName, id).ShouldBe(credential);
            store.Load();
            store.Authenticate(credential).ShouldBe(id);
            Directory.Exists(Path.Combine(folder.FullName, "keys")).ShouldBe(!OperatingSystem.IsWindows());
        }
        finally
        {
            store.Close();
            folder.Delete(true);
        }
    }

    [Test]
    public void McpLibraryIsIndependentOfDesktopUi()
    {
        typeof(McpServerService).Assembly.GetReferencedAssemblies()
            .Where(a => a.Name!.StartsWith("Avalonia") || a.Name is "TEdit" or "TEdit5" or "PresentationFramework" or "PresentationCore")
            .ShouldBeEmpty();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments("javascript")]
    [Arguments("lua")]
    public async Task ScriptWorkerChangesStayInSingleDocument(string language)
    {
        using var model = CreateEditor();
        var editor = new McpEditor(model);
        var exe = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "TEdit5.exe" : "TEdit5");
        var host = new ScriptHost(editor, exe);
        var script = new ScriptInput(language, "draw.fillRegion(5,6,7,8,'tile',1,false,-1)\ndraw.placeSprite(15,15,337,0,false)\nlog.print(tile.getTileType(5,6))\nworld.set('hardMode', true)");
        var outcome = await host.Run(script, editor.WorldOperations.Revision!.Value, default);
        await Assert.That(outcome).IsNotNull();
        await Assert.That(outcome.Status == "succeeded").IsTrue().Because(outcome.ErrorCode ?? outcome.Status);
        await Assert.That(outcome.ChangedTiles).IsEqualTo(15);
        await Assert.That(outcome.Script!.Log.ShouldHaveSingleItem()).IsEqualTo("1");
        var doc = model.SelectedDocument!;
        await Assert.That(doc.World.Tiles[16, 17].Type).IsEqualTo(337);
        await Assert.That(doc.UndoManager.History).HasSingleItem();
        doc.NavigateHistory(0);
        await Assert.That(doc.World.Tiles[16, 17].IsActive).IsFalse();
        await Assert.That(doc.World.Tiles[5, 6].IsActive).IsFalse();
        await Assert.That(doc.World.HardMode).IsTrue();
        await Assert.That(doc.IsModified).IsTrue();
        editor.Detach();
    }
}
