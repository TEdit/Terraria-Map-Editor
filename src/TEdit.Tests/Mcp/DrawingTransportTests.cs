using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reactive.Threading.Tasks;
using System.Text.Json;
using System.Windows.Media.Imaging;
using ModelContextProtocol.Client;
using TEdit.Mcp;
using TEdit.Render;
using TEdit.Tests.Scripting;
using TEdit.ViewModel;
using Shouldly;

namespace TEdit.Tests.Mcp;

[NotInParallel]
public class DrawingTransportTests
{
    [Test]
    public async Task AuthenticatedRectangleRendersAndUndoesThroughEditor()
    {
        var ui = ProductionExecutionTests.Ui.Value;
        var world = ExecutionWorldFixture.Create();
        var vm = await ui.InvokeAsync(() => new WorldViewModel { IsAutoSaveEnabled = false, CurrentWorld = world });
        var temp = Directory.CreateTempSubdirectory("tedit-draw-");
        var host = new McpServerService(new WpfMcpEditor(vm, ui), temp.FullName);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            await ui.InvokeAsync(async () =>
            {
                vm.PixelMap = new PixelMapManager();
                vm.PixelMap.InitializeBuffers(world.TilesWide, world.TilesHigh);
                await vm.UpdateRenderWorldAsync();
            }).Task.Unwrap();
            var before = world.Tiles[10,10];
            var color = vm.PixelMap.GetPixelColor(10,10);
            using var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            await host.ApplyAsync(new(true, port, AllowEdits: true));
            host.State.ShouldBe(HostState.Running);
            await using var client = await McpClient.CreateAsync(new HttpClientTransport(new() { Endpoint = new Uri(host.Endpoint),
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = "Bearer " + host.Profiles.Issue("Drawing test") }
            }), cancellationToken: timeout.Token);
            client.ServerInstructions.ShouldNotBeNull().ShouldContain("recommend that the user save a separate backup copy", Case.Sensitive);
            async Task<JsonElement> Call(string name, Dictionary<string,object?>? args = null)
            {
                var result = await client.CallToolAsync(name,args,cancellationToken:timeout.Token);
                return result.StructuredContent!.Value;
            }
            var status = (await Call("get_status")).GetProperty("data");
            status.GetProperty("access").GetString().ShouldBe("drawing");
            var revision = status.GetProperty("world");
            var args = new Dictionary<string,object?> {
                ["instanceId"]=host.Instance, ["requestId"]=Guid.CreateVersion7(), ["worldId"]=revision.GetProperty("worldId").GetGuid(),
                ["worldRevision"]=revision.GetProperty("revision").GetInt64(), ["x"]=10,["y"]=10,["endX"]=49,["endY"]=29,
                ["layer"]="tile",["material"]=2,["filled"]=false,["thickness"]=2,["selectionOnly"]=false,["matchId"]=-1 };
            var id = (await Call("draw_rectangle",args)).GetProperty("data").GetProperty("id").GetGuid();
            JsonElement op;
            do
            {
                op = (await Call("get_operation",new(){["operationId"]=id})).GetProperty("data");
                if (op.GetProperty("status").GetString() != "running") break;
                await Task.Delay(15,timeout.Token);
            } while (true);
            op.GetProperty("status").GetString().ShouldBe("succeeded");
            op.GetProperty("changedTiles").GetInt32().ShouldBe(224);
            (await Call("draw_rectangle",args)).GetProperty("data").GetProperty("id").GetGuid().ShouldBe(id);
            args["filled"]=true;
            (await Call("draw_rectangle",args)).GetProperty("errorCode").GetString().ShouldBe("payload_conflict");
            await ui.InvokeAsync(async () =>
            {
                vm.UndoManager.CurrentIndex.ShouldBe(1);
                vm.PixelMap.GetPixelColor(10,10).ShouldNotBe(color);
                world.Tiles[49,29].Type.ShouldBe((ushort)2);
                world.Tiles[12,12].Type.ShouldNotBe((ushort)2);
                var evidence = Environment.GetEnvironmentVariable("TEDIT_DRAWING_EVIDENCE");
                if (!string.IsNullOrEmpty(evidence))
                {
                    Directory.CreateDirectory(evidence);
                    var png = new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(vm.MinimapImage));
                    using var output = File.Create(Path.Combine(evidence,"rectangle.png"));
                    png.Save(output);
                    TEdit.Terraria.World.Save(world, Path.Combine(evidence,"rectangle.wld"), incrementRevision:false);
                }
                await vm.UndoCommand.Execute().ToTask();
                world.Tiles[10,10].ShouldBe(before);
                vm.PixelMap.GetPixelColor(10,10).ShouldBe(color);
                await vm.RedoCommand.Execute().ToTask();
                world.Tiles[10,10].Type.ShouldBe((ushort)2);
            }).Task.Unwrap();
        }
        finally
        {
            await host.ApplyAsync(new());
            await ui.InvokeAsync(() => vm.CurrentWorld = null!);
            temp.Delete(true);
        }
    }
}
