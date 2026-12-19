using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using TEdit.Mcp;
using TEdit.Configuration;
using TEdit.Tests.Scripting;
using TEdit.ViewModel;
using Shouldly;

namespace TEdit.Tests.Mcp;

[NotInParallel]
public class McpHostTests
{
    [Test]
    public async Task SuccessfulMcpLoadClosesTheWorldExplorer()
    {
        await using var session = new McpEditorSession();
        await session.Open();
        var path = Path.Combine(session.Temp.FullName, "replacement.wld");
        await TEdit.Terraria.World.SaveAsync(ExecutionWorldFixture.Create(), path, incrementRevision: false);
        var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        View.Popups.WorldExplorerWindow? explorer = null;
        var showing = session.Ui.InvokeAsync(() =>
        {
            TEdit.Framework.Threading.TaskFactoryHelper.Initialize();
            explorer = new View.Popups.WorldExplorerWindow(session.Vm);
            explorer.Loaded += (_, _) => opened.TrySetResult();
            explorer.ShowDialog();
        }).Task;

        try
        {
            await opened.Task.WaitAsync(session.Deadline.Token);
            var badLoad = await session.Writer.CallToolAsync("load_world", new Dictionary<string, object?>
                { ["path"] = Path.Combine(session.Temp.FullName, "missing.wld") }, cancellationToken: session.Deadline.Token);
            badLoad.IsError.ShouldBe((bool?)true);
            (await session.Ui.InvokeAsync(() => explorer!.IsVisible)).ShouldBeTrue();

            var result = await session.Call(session.Writer, "load_world", new() { ["path"] = path });
            result.GetProperty("loaded").GetBoolean().ShouldBeTrue();
            await showing.WaitAsync(session.Deadline.Token);
            (await session.Ui.InvokeAsync(() => explorer!.IsVisible)).ShouldBeFalse();
        }
        finally
        {
            await session.Ui.InvokeAsync(() =>
            {
                if (explorer is { IsVisible: true }) explorer.Close();
            });
        }
    }

    [Test]
    public async Task OldSharedSettingsStillRequireAValidTokenForWorldLoading()
    {
        await using var s = new McpEditorSession();
        await s.Open(edits: false);
        var invalid = Guid.NewGuid();
        File.WriteAllText(Path.Combine(s.Temp.FullName, invalid + ".profile"), "unreadable test profile");
        File.WriteAllText(Path.Combine(s.Temp.FullName, "invalid-name.profile"), "invalid test profile");
        var saved = JsonSerializer.Deserialize<UserSettings>(
            """{"McpServer":{"Enabled":true,"AllowEdits":true,"SharedLocalAccess":true}}""")!.McpServer;
        await s.Host.ApplyAsync(saved with { Port = s.Host.Preferences.Port });
        s.Host.State.ShouldBe(HostState.Running);
        s.Host.Profiles.List().ShouldHaveSingleItem().Key.ShouldBe(s.ProfileId);
        var credential = s.Host.Profiles.Issue("World load regression");
        using var http = new HttpClient(new HttpClientHandler { UseProxy = false });

        async Task<HttpStatusCode> Load(string? bearer)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, s.Host.Endpoint);
            request.Headers.Accept.ParseAdd("application/json, text/event-stream");
            if (bearer != null) request.Headers.Authorization = new("Bearer", bearer);
            request.Content = new StringContent(
                """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"load_world","arguments":{"path":"missing.wld"}}}""",
                Encoding.UTF8, "application/json");
            using var reply = await http.SendAsync(request, s.Deadline.Token);
            if (reply.IsSuccessStatusCode)
                (await reply.Content.ReadAsStringAsync(s.Deadline.Token)).ShouldContain("invalid_world_path", Case.Sensitive);
            return reply.StatusCode;
        }

        (await Load(null)).ShouldBe(HttpStatusCode.Unauthorized);
        (await Load("invalid")).ShouldBe(HttpStatusCode.Unauthorized);
        (await Load(credential)).ShouldBe(HttpStatusCode.OK);
        await s.Host.RevokeAsync(Guid.ParseExact(credential[..32], "N"));
        (await Load(credential)).ShouldBe(HttpStatusCode.Unauthorized);
        s.Vm.CurrentWorld.ShouldBeSameAs(s.World);
    }

    [Test]
    public async Task ObserveActualTransportAndLifecycle()
    {
        var ui = ProductionExecutionTests.Ui.Value;
        var vm = await ui.InvokeAsync(() => new WorldViewModel { IsAutoSaveEnabled = false });
        var directory = Directory.CreateTempSubdirectory("tedit-mcp-");
        var host = new McpServerService(new WpfMcpEditor(vm, ui), directory.FullName);
        using var occupied = new TcpListener(IPAddress.Loopback, 0);
        occupied.Start();
        var port = ((IPEndPoint)occupied.LocalEndpoint).Port;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var http = new HttpClient(new HttpClientHandler { UseProxy = false });
        var settings = new McpPreferences(true, port);
        var releasing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await host.ApplyAsync(settings);
            host.State.ShouldBe(HostState.PortBusy);
            occupied.Stop();
            await host.ApplyAsync(settings);
            host.State.ShouldBe(HostState.Running);
            var other = new McpServerService(new WpfMcpEditor(vm, ui), directory.FullName);
            await other.ApplyAsync(settings);
            other.State.ShouldBe(HostState.OtherEditor);
            var firstEndpoint = host.Endpoint;
            var listeners = System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();
            foreach (var e in listeners.Where(e => e.Port == port)) IPAddress.IsLoopback(e.Address).ShouldBeTrue();
            listeners.ShouldContain(e => e.Port == port && e.Address.Equals(IPAddress.Loopback));
            var token = host.Profiles.Issue("Test A");
            var tokenB = host.Profiles.Issue("Test B");
            await ui.InvokeAsync(() =>
            {
                var options = new View.Popups.SettingsWindow(vm, host);
                try
                {
                    var prompt = ((System.Windows.Controls.TextBox)options.FindName("McpSetup")).Text;
                    prompt.ShouldContain(host.Endpoint, Case.Sensitive);
                    prompt.ShouldContain("get_status", Case.Sensitive);
                    prompt.ShouldNotContain(token, Case.Sensitive);
                    prompt.ShouldNotContain(tokenB, Case.Sensitive);
                }
                finally { options.Close(); }
            });
            File.ReadAllText(Path.Combine(directory.FullName, "endpoint.json")).ShouldNotContain(token, Case.Sensitive);
            JsonSerializer.Serialize(settings).ShouldNotContain(token, Case.Sensitive);
            async Task<HttpStatusCode> Probe(string? auth, string? authority = null, string? origin = null)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, host.Endpoint);
                if (authority != null) request.Headers.Host = authority;
                if (origin != null) request.Headers.Add("Origin", origin);
                if (auth != null) request.Headers.Add("Authorization", "Bearer " + auth);
                using var response = await http.SendAsync(request, timeout.Token);
                return response.StatusCode;
            }
            (await Probe(null)).ShouldBe(HttpStatusCode.Unauthorized);
            (await Probe("invalid")).ShouldBe(HttpStatusCode.Unauthorized);
            (await Probe(token, "example.invalid")).ShouldBe(HttpStatusCode.Forbidden);
            (await Probe(token, origin: "https://example.invalid")).ShouldBe(HttpStatusCode.Forbidden);
            await using var client = await McpClient.CreateAsync(new HttpClientTransport(new()
            {
                Endpoint = new Uri(host.Endpoint), TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = "Bearer " + token }
            }), cancellationToken: timeout.Token);
            client.ServerInstructions.ShouldNotBeNull().ShouldContain("Before the first edit in every editing session", Case.Sensitive);
            client.ServerInstructions.ShouldNotBeNull().ShouldContain("save a separate backup copy", Case.Sensitive);
            var tools = await client.ListToolsAsync(cancellationToken: timeout.Token);
            tools.Select(t => t.Name).Order().ToArray().ShouldBe(new[] { "cancel_operation", "capture_world_region", "dismiss_editor_prompt", "get_api_reference",
                "get_map_view", "get_operation", "get_selection", "get_status", "get_world_info", "load_world",
                "read_region", "search_metadata", "set_map_view", "set_map_view_option" });
            tools.Where(t => t.Name == "capture_world_region").ShouldHaveSingleItem().ProtocolTool.OutputSchema.ShouldBeNull();
            foreach (var t in tools.Where(t => t.Name != "capture_world_region")) t.ProtocolTool.OutputSchema!.Value.GetProperty("type").GetString().ShouldBe("object");
            async Task<JsonElement> Call(string name, Dictionary<string,object?>? args = null)
            {
                var result = await client.CallToolAsync(name, args, cancellationToken: timeout.Token);
                (result.IsError == true).ShouldBe(result.StructuredContent!.Value.GetProperty("errorCode").ValueKind != JsonValueKind.Null);
                var json = result.Content.OfType<TextContentBlock>().ShouldHaveSingleItem().Text;
                System.Text.Encoding.UTF8.GetByteCount(json).ShouldBeInRange(1, 16384);
                var parsed = JsonSerializer.Deserialize<JsonElement>(json);
                JsonElement.DeepEquals(parsed, result.StructuredContent!.Value).ShouldBeTrue();
                return parsed;
            }
            (await Call("get_world_info")).GetProperty("errorCode").GetString().ShouldBe("no_world");
            var status = (await Call("get_status")).GetProperty("data");
            status.GetProperty("instanceId").GetGuid().ShouldBe(host.Instance);
            status.GetProperty("pendingPrompts").GetArrayLength().ShouldBe(0);
            (await Call("dismiss_editor_prompt", new() { ["promptId"] = Guid.NewGuid() }))
                .GetProperty("errorCode").GetString().ShouldBe("editing_disabled");
            (await Call("load_world", new() { ["path"] = "test.wld" })).GetProperty("errorCode").GetString().ShouldBe("editing_disabled");
            (await Call("set_map_view", new() { ["x"] = 0, ["y"] = 0, ["zoom"] = 8 })).GetProperty("errorCode").GetString().ShouldBe("editing_disabled");
            (await Call("set_map_view_option", new() { ["option"] = "textures", ["enabled"] = false })).GetProperty("errorCode").GetString().ShouldBe("editing_disabled");
            (await Call("search_metadata", new() { ["kind"]="tile", ["limit"]=2 })).GetProperty("data").GetProperty("items").GetArrayLength().ShouldBe(2);
            (await Call("get_api_reference", new(){["limit"]=17})).GetProperty("errorCode").GetString().ShouldBe("invalid_page");
            (await Call("get_api_reference",new(){["limit"]=2})).GetProperty("data").GetProperty("items").GetArrayLength().ShouldBe(2);
            (await Call("cancel_operation", new(){["operationId"]=Guid.NewGuid()})).GetProperty("errorCode").GetString().ShouldBe("operation_not_found");
            await ui.InvokeAsync(() => vm.CurrentWorld = ExecutionWorldFixture.Create());
            vm.WorldOperations.TryAcquire(true, null, out var editing).ShouldBe(TEdit.Scripting.Execution.OperationRejection.None);
            using (editing) (await Call("get_world_info")).GetProperty("errorCode").GetString().ShouldBe("busy");
            await Call("get_selection");
            await Call("get_world_info");
            (await Call("get_map_view")).GetProperty("errorCode").GetString().ShouldBe("view_unavailable");
            (await Call("capture_world_region", new()
                { ["x"] = 0, ["y"] = 0, ["width"] = int.MaxValue, ["height"] = 2 })).GetProperty("errorCode").GetString().ShouldBe("invalid_region");
            var args = new Dictionary<string,object?> { ["x"]=0, ["y"]=0, ["width"]=8, ["height"]=8 };
            (await Call("read_region",args)).GetProperty("data").GetProperty("snapshot").GetProperty("cells").GetArrayLength().ShouldBe(64);
            args["width"] = int.MaxValue;
            (await Call("read_region",args)).GetProperty("errorCode").GetString().ShouldBe("invalid_region");
            var owner = host.Profiles.Authenticate(token)!.Value;
            var entered = new TaskCompletionSource();
            var op = host.Operations.Start(owner, host.Instance, Guid.CreateVersion7(), "hash", async ct =>
            {
                try { await Task.Delay(Timeout.Infinite, ct); }
                finally { entered.SetResult(); await releasing.Task; }
            }).Operation!;
            (await Call("get_operation", new(){["operationId"]=op.Id})).GetProperty("data").GetProperty("status").GetString().ShouldBe("running");
            var stopping = host.ApplyAsync(new());
            await entered.Task.WaitAsync(timeout.Token);
            try
            {
                stopping.IsCompleted.ShouldBeFalse();
                await other.ApplyAsync(settings);
                other.State.ShouldBe(HostState.OtherEditor);
                (await Probe(token)).ShouldBe(HttpStatusCode.ServiceUnavailable);
            }
            finally { releasing.TrySetResult(); }
            await stopping;
            host.State.ShouldBe(HostState.Disabled);
            (await Should.ThrowAsync<Exception>(() => http.GetAsync(firstEndpoint))).ShouldBeOfType<HttpRequestException>();
            await host.ApplyAsync(settings);
            host.Endpoint.ShouldNotBe(firstEndpoint);
            using var obsolete = new HttpRequestMessage(HttpMethod.Post, firstEndpoint);
            obsolete.Headers.Add("Authorization", "Bearer " + tokenB);
            using var stale = await http.SendAsync(obsolete, timeout.Token);
            stale.StatusCode.ShouldBe(HttpStatusCode.NotFound);
            var revokedWork = host.Operations.Start(owner, host.Instance, Guid.CreateVersion7(), "hash", ct => Task.Delay(Timeout.Infinite, ct)).Operation!;
            await host.RevokeAsync(owner);
            host.Operations.Find(null, revokedWork.Id, false)!.Status.ShouldBe("canceled");
            host.Operations.Start(owner, host.Instance, Guid.CreateVersion7(), "hash", _ => Task.CompletedTask).ErrorCode.ShouldBe("profile_revoked");
            (await Probe(token)).ShouldBe(HttpStatusCode.Unauthorized);
            (await Probe(tokenB)).ShouldNotBe(HttpStatusCode.Unauthorized);
            host.Profiles.Authenticate(token).ShouldBeNull();
        }
        finally
        {
            releasing.TrySetResult();
            await host.ApplyAsync(new());
            await ui.InvokeAsync(() => vm.CurrentWorld = null!);
            directory.Delete(true);
        }
    }

    [Test]
    public async Task OptionsCancelDiscardsHostDraft()
    {
        var ui = ProductionExecutionTests.Ui.Value;
        await ui.InvokeAsync(() =>
        {
            var vm = new WorldViewModel { IsAutoSaveEnabled = false };
            var server = new McpServerService(new WpfMcpEditor(vm, ui), Path.GetTempPath());
            var saved = UserSettingsService.Current.McpServer;
            var dialog = new View.Popups.SettingsWindow(vm, server);
            var toggle = (System.Windows.Controls.CheckBox)dialog.FindName("McpEnabled");
            toggle.IsChecked = !saved.Enabled;
            var port = (System.Windows.Controls.TextBox)dialog.FindName("McpPort");
            port.Text = "49211";
            ((System.Windows.Controls.Button)dialog.FindName("CancelSettings")).RaiseEvent(
                new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            UserSettingsService.Current.McpServer.ShouldBe(saved);
            server.State.ShouldBe(HostState.Disabled);
        });
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Test]
    public async Task LedgerScopesRetriesAndRetainsOwnershipUntilCleanup()
    {
        var clock = new Clock();
        var instance = Guid.NewGuid();
        var ledger = new McpOperations(instance, clock, _ => true);
        var owner = Guid.NewGuid();
        var request = Guid.CreateVersion7(clock.Now);
        var op = ledger.Start(owner, instance, request, "a", ct => Task.Delay(Timeout.Infinite, ct));
        op.ErrorCode.ShouldBeNull();
        ledger.Start(owner, instance, request, "a", _ => throw new Exception()).Operation.ShouldBe(op.Operation);
        ledger.Start(owner, instance, request, "b", _ => throw new Exception()).ErrorCode.ShouldBe("payload_conflict");
        ledger.Find(Guid.NewGuid(),op.Operation!.Id,true).ShouldBeNull();
        ledger.Start(owner, Guid.NewGuid(),request,"a", _ => Task.CompletedTask).ErrorCode.ShouldBe("instance_changed");
        ledger.Start(owner, instance,Guid.Empty,"a", _ => Task.CompletedTask).ErrorCode.ShouldBe("invalid_request_id");
        using var detached = new CancellationTokenSource();
        ledger.ObserveRequest(owner, op.Operation.Id, detached.Token).Dispose();
        detached.Cancel();
        ledger.Find(owner, op.Operation.Id, false)!.Status.ShouldBe("running");
        using var protocol = new CancellationTokenSource();
        using var registration = ledger.ObserveRequest(owner, op.Operation.Id, protocol.Token);
        protocol.Cancel();
        (new[] { "cancel_requested", "canceled" }).ShouldContain(ledger.Find(owner, op.Operation.Id, false)!.Status);
        await ledger.DrainAsync(owner);
        ledger.Find(owner,op.Operation.Id,false)!.Status.ShouldBe("canceled");
        clock.Now += TimeSpan.FromMinutes(11);
        ledger.Find(owner,op.Operation.Id,false).ShouldBeNull();
        ledger.Start(owner, instance, request,"a",_=>Task.CompletedTask).ErrorCode.ShouldBe("expired_request");
    }
}
