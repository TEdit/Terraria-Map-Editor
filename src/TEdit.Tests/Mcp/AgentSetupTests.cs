using System.IO;
using System.Text.Json;
using System.IO.Pipelines;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using ModelContextProtocol.Client;
using TEdit.Mcp;
using Shouldly;

namespace TEdit.Tests.Mcp;

[NotInParallel]
public class AgentSetupTests
{
    [Test]
    public void ClientExportsUseTheirOwnKeysAndKeepCredentialsOutOfThePreview()
    {
        const string exe = @"C:\TEdit user's folder 地图🌎\TEdit.exe";
        const string url = "http://127.0.0.1:5500/mcp/1234567890ab4def8123456789abcdef";
        var id = Guid.NewGuid();
        foreach (var product in Enum.GetValues<AgentProduct>())
        foreach (bool workspace in AgentSetup.SupportsWorkspace(product) ? new[] { true, false } : [false])
        {
            var setup = AgentSetup.Create(product, workspace, url, exe, id);
            setup.Preview.ShouldNotContain("Bearer", Case.Sensitive);
            setup.Preview.ShouldContain(url, Case.Sensitive);
            if (setup.Extension == "ps1")
            {
                setup.Preview.ShouldContain("--scope user", Case.Sensitive);
                setup.Preview.ShouldContain("user''s folder", Case.Sensitive);
                continue;
            }
            if (setup.Extension == "toml")
            {
                setup.Preview.ShouldStartWith("[mcp_servers.tedit]", Case.Sensitive);
                setup.Preview.ShouldContain("地图🌎", Case.Sensitive);
                continue;
            }
            using var parsed = JsonDocument.Parse(setup.Preview);
            var entry = product == AgentProduct.Generic ? parsed.RootElement : parsed.RootElement
                .GetProperty(product == AgentProduct.VsCode ? "servers" : "mcpServers").GetProperty("tedit");
            entry.GetProperty("command").GetString().ShouldBe(exe);
            entry.GetProperty("args").EnumerateArray().Select(a => a.GetString()).ShouldBe(new[] { "--mcp-stdio", url, "--profile", id.ToString("N") });
        }
    }

    [Test]
    public void ExportOnlyCreatesNewFiles()
    {
        var folder = Directory.CreateTempSubdirectory("tedit-agent-");
        try
        {
            var target = Path.Combine(folder.FullName, "mcp.json");
            File.WriteAllText(target, """{"servers":{"other":{}}}""");
            var setup = new AgentSetup("mcp.json", """{"servers":{"tedit":{}}}""", "json");
            Should.Throw<Exception>(() => setup.ExportNewFile(target)).ShouldBeOfType<IOException>();
            File.ReadAllText(target).ShouldBe("""{"servers":{"other":{}}}""");
            var fresh = Path.Combine(folder.FullName, "export.json");
            setup.ExportNewFile(fresh);
            File.ReadAllText(fresh).TrimEnd().ShouldBe(setup.Preview);
        }
        finally { folder.Delete(true); }
    }

    [Test]
    public async Task SecondProfileCannotReadOrCancelPrivateWorkOrBypassAnEditorLease()
    {
        await using var s = new McpEditorSession();
        await s.Open();
        async Task<McpClient> NewClient(string name)
        {
            var id = Guid.ParseExact(s.Host.Profiles.Issue(name)[..32], "N");
            return await AgentBridge.ConnectAsync(s.Host.Endpoint, id, s.Temp.FullName, s.Deadline.Token);
        }

        await using var first = await NewClient("first");
        await using var second = await NewClient("second");
        var status = await s.Call(second, "get_status");
        var revision = status.GetProperty("world");
        var args = new Dictionary<string, object?>
        {
            ["instanceId"] = s.Host.Instance, ["requestId"] = status.GetProperty("nextRequestId").GetGuid(),
            ["worldId"] = revision.GetProperty("worldId").GetGuid(), ["worldRevision"] = revision.GetProperty("revision").GetInt64(),
            ["x"] = 2, ["y"] = 2, ["endX"] = 3, ["endY"] = 3, ["layer"] = "wall", ["material"] = 1,
            ["filled"] = true, ["thickness"] = 1, ["selectionOnly"] = false, ["matchId"] = -1
        };
        s.Vm.WorldOperations.TryAcquire(true, null, out var editing).ShouldBe(TEdit.Scripting.Execution.OperationRejection.None);
        using (editing)
        {
            var operation = await s.Call(second, "draw_rectangle", args);
            var lookup = new Dictionary<string, object?> { ["operationId"] = operation.GetProperty("id").GetGuid() };
            foreach (var name in new[] { "get_operation", "cancel_operation" })
            {
                var hidden = await first.CallToolAsync(name, lookup, cancellationToken: s.Deadline.Token);
                hidden.StructuredContent!.Value.GetProperty("errorCode").GetString().ShouldBe("operation_not_found");
            }
            do { operation = await s.Call(second, "get_operation", lookup); }
            while (operation.GetProperty("status").GetString() == "running");
            operation.GetProperty("errorCode").GetString().ShouldBe("busy");
            s.Vm.UndoManager.CurrentIndex.ShouldBe(0);
        }
    }

    [Test]
    public async Task PinnedClientsHonorPermissionChangesRevocationAndHostShutdown()
    {
        await using var s = new McpEditorSession();
        await s.Open();
        string original = s.Host.Endpoint;
        await using var pinned = await Connect(original, s.ProfileId);
        pinned.ServerInstructions.ShouldNotBeNull().ShouldContain("backup copy", Case.Sensitive);
        var settings = s.Host.Preferences with { AllowEdits = false };
        await s.Host.ApplyAsync(settings);
        await Should.ThrowAsync<Exception>(async () => await pinned.ListToolsAsync(cancellationToken: s.Deadline.Token));
        var obsolete = await Should.ThrowAsync<Exception>(() => Connect(original, s.ProfileId));
        obsolete.GetBaseException().Message.ShouldBe(TEdit.Properties.Language.agent_refresh);
        Guid NewProfile() => Guid.ParseExact(s.Host.Profiles.Issue("test client")[..32], "N");
        var id = NewProfile();
        await using var client = await Connect(s.Host.Endpoint, id);
        // Run the production stdio handlers over two independent streams without using the user's profile directory.
        var requests = new Pipe();
        var replies = new Pipe();
        await using var bridge = McpServer.Create(new StreamServerTransport(requests.Reader.AsStream(), replies.Writer.AsStream()),
            AgentBridge.CreateOptions(client));
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(s.Deadline.Token);
        var serving = bridge.RunAsync(stopping.Token);
        await using var downstream = await McpClient.CreateAsync(
            new StreamClientTransport(requests.Writer.AsStream(), replies.Reader.AsStream()), cancellationToken: s.Deadline.Token);
        (await s.Call(downstream, "get_status")).GetProperty("connectionMode").GetString().ShouldBe("client_profile");
        var tools = await downstream.ListToolsAsync(cancellationToken: s.Deadline.Token);
        tools.ShouldNotContain(t => t.Name == "execute_script" || t.Name == "draw_rectangle");
        var status = await s.Call(client, "get_status");
        status.GetProperty("access").GetString().ShouldBe("inspect_only");
        await s.Host.RevokeAsync(id);
        await Should.ThrowAsync<Exception>(async () => await client.ListToolsAsync(cancellationToken: s.Deadline.Token));
        await Should.ThrowAsync<Exception>(async () => await downstream.ListToolsAsync(cancellationToken: s.Deadline.Token));
        await stopping.CancelAsync();
        try { await serving; } catch (OperationCanceledException) when (stopping.IsCancellationRequested) { }
        await using var replacement = await Connect(s.Host.Endpoint, NewProfile());
        (await s.Call(replacement, "get_status")).GetProperty("connectionMode").GetString().ShouldBe("client_profile");
        var previous = s.Host.Endpoint;
        await s.Host.ApplyAsync(new());
        var disabled = await Should.ThrowAsync<Exception>(() => Connect(previous, s.ProfileId));
        disabled.GetBaseException().Message.ShouldBe(TEdit.Properties.Language.agent_missing);
        using var occupied = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, new Uri(previous).Port);
        occupied.Start();
        var busy = await Should.ThrowAsync<Exception>(() => Connect(previous, s.ProfileId));
        busy.GetBaseException().Message.ShouldBe(TEdit.Properties.Language.ResourceManager.GetString("mcp_host_PortBusy"));

        Task<McpClient> Connect(string endpoint, Guid owner) =>
            AgentBridge.ConnectAsync(endpoint, owner, s.Temp.FullName, s.Deadline.Token);
    }
}
