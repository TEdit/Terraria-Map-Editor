using System.Diagnostics;
using System.Reactive.Threading.Tasks;
using System.Text;
using System.Text.Json;
using System.Windows.Threading;
using TEdit.Mcp.Scripting;
using Shouldly;

namespace TEdit.Tests.Mcp;

[NotInParallel]
public class ScriptSessionTests
{
    private static Dictionary<string, object?> Args(string language, string source) =>
        new() { ["language"] = language, ["source"] = source };

    [Test]
    [Arguments("javascript")]
    [Arguments("lua")]
    public async Task PublishedExamplesRunAndShareOneUndoStep(string language)
    {
        await using var s = new McpEditorSession();
        await s.Open(scripts: true);
        s.Writer.ServerInstructions.ShouldNotBeNull().ShouldContain("backup copy", Case.Sensitive);
        var reference = await s.Call(s.Writer, "get_script_reference", new() { ["language"] = language });
        reference.GetProperty("functions").GetArrayLength().ShouldBe(ScriptWorker.Api.Sum(m => m.Methods.Length));
        foreach (string example in new[] { "inspect", "draw", "compose" })
        {
            string source = reference.GetProperty("examples").GetProperty(example).GetString()!;
            var args = Args(language, source);
            var before = s.Vm.UndoManager.CurrentIndex;
            var id = await s.Start("execute_script", args);
            var op = await s.Finish(id);
            (op.GetProperty("status").GetString() == "succeeded").ShouldBeTrue(op.ToString());
            var log = op.GetProperty("script").GetProperty("log");
            if (example == "inspect")
            {
                log.GetArrayLength().ShouldBe(3);
                s.Vm.UndoManager.CurrentIndex.ShouldBe(before);
                continue;
            }
            s.Vm.UndoManager.CurrentIndex.ShouldBe(before + 1);
            op.GetProperty("changedTiles").GetInt32().ShouldBe(example == "draw" ? 16 : 25);
            if (example == "compose") log[0].GetString().ShouldBe("1");
            await using var reconnected = await s.Connect();
            (await s.Call(reconnected, "execute_script", args)).GetProperty("id").GetGuid().ShouldBe(id);
            args["source"] = "log.print(42)";
            var conflict = await reconnected.CallToolAsync("execute_script", args, cancellationToken: s.Deadline.Token);
            conflict.StructuredContent!.Value.GetProperty("errorCode").GetString().ShouldBe("payload_conflict");
            await s.Ui.InvokeAsync(async () =>
            {
                s.World.Tiles[10, 10].IsActive.ShouldBeTrue();
                await s.Vm.UndoCommand.Execute().ToTask();
                s.World.Tiles[10, 10].IsActive.ShouldBeFalse();
                s.World.Tiles[12, 12].Wall.ShouldBe((ushort)0);
            }).Task.Unwrap();
        }
    }

    [Test]
    [Arguments("javascript")]
    [Arguments("lua")]
    public async Task ComposedDrawingUsesCapturedSelectionAndRestoresEntities(string language)
    {
        await using var s = new McpEditorSession();
        await s.Open(scripts: true);
        await s.Ui.InvokeAsync(() => s.Vm.Selection.SetRectangle(new(20, 20), new(32, 32)));
        var source = """
            draw.line(23,20,19,20,1,'wall',1,true,-1)
            draw.ellipse(25,20,28,23,false,1,'wall',1,true,-1)
            draw.placeSprite(30,28,21,0,true)
            """;
        var result = await s.Finish(await s.Start("execute_script", Args(language, source)));
        (result.GetProperty("status").GetString() == "succeeded").ShouldBeTrue(result.ToString());
        result.GetProperty("changedTiles").GetInt32().ShouldBe(16);
        s.World.Tiles[19,20].Wall.ShouldBe((ushort)0);
        s.World.Chests.ShouldHaveSingleItem();
        await s.Ui.InvokeAsync(async () =>
        {
            s.Vm.UndoManager.CurrentIndex.ShouldBe(1);
            await s.Vm.UndoCommand.Execute().ToTask();
            s.World.Chests.ShouldBeEmpty();
            s.World.Tiles[20,20].Wall.ShouldBe((ushort)0);
        }).Task.Unwrap();
    }

    [Test]
    [Arguments("javascript", "let x = ;")]
    [Arguments("lua", "local x = )")]
    public async Task ReportsSourceLocationsAndUndoableRuntimeErrors(string language, string invalid)
    {
        await using var s = new McpEditorSession();
        await s.Open(scripts: true);
        var syntax = await s.Finish(await s.Start("execute_script", Args(language, "\n" + invalid)));
        syntax.GetProperty("errorCode").GetString().ShouldBe("syntax_error");
        syntax.GetProperty("script").GetProperty("diagnostic").GetProperty("line").GetInt32().ShouldBe(2);
        var partial = await s.Finish(await s.Start("execute_script", Args(language,
            "draw.fillRegion(10,10,12,10,'wall',1,false,-1)\ntools.save()")));
        partial.GetProperty("errorCode").GetString().ShouldBe("runtime_error");
        partial.GetProperty("partialChanges").GetBoolean().ShouldBeTrue();
        partial.GetProperty("changedTiles").GetInt32().ShouldBe(3);
        partial.GetProperty("script").GetProperty("diagnostic").GetProperty("line").GetInt32().ShouldBe(2);
        await s.Ui.InvokeAsync(async () =>
        {
            await s.Vm.UndoCommand.Execute().ToTask();
            s.World.Tiles[11, 10].Wall.ShouldBe((ushort)0);
        }).Task.Unwrap();
    }

    [Test]
    [Arguments("javascript", "while(true){}", "instruction_limit")]
    [Arguments("lua", "while true do end", "instruction_limit")]
    [Arguments("javascript", "function nest(n){return 1+nest(n+1)} nest(0)", "recursion_limit")]
    [Arguments("lua", "local function nest(n) return 1+nest(n+1) end nest(0)", "recursion_limit")]
    [Arguments("javascript", "let a='x'; for(let i=0;i<26;i++) a=a+a; log.print(a.length)", "memory_limit")]
    [Arguments("lua", "local a='x'; for i=1,24 do a=a..a; for j=1,256 do end end", "memory_limit")]
    [Arguments("javascript", "for(let i=0;i<40;i++) log.print(i)", "log_limit")]
    [Arguments("lua", "for i=1,40 do log.print(i) end", "log_limit")]
    [Arguments("javascript", "log.print('x'.repeat(1025))", "argument_limit")]
    [Arguments("lua", "local a='x'; for i=1,11 do a=a..a end; log.print(a)", "argument_limit")]
    [Arguments("lua", "for i=1,300 do tile.getWall(0,0) end", "call_limit")]
    [Arguments("javascript", "for(let i=0;i<8;i++) draw.fillRegion(0,0,99,99,'wall',1,false,-1)", "work_limit")]
    public async Task LimitsRunInDisposableWorkers(string language, string source, string expected)
    {
        await using var s = new McpEditorSession();
        await s.Open(scripts: true);
        var elapsed = Stopwatch.StartNew();
        var op = await s.Finish(await s.Start("execute_script", Args(language, source)));
        TestContext.Current!.OutputWriter.WriteLine($"{language} {expected}: {elapsed.ElapsedMilliseconds} ms");
        (op.GetProperty("errorCode").GetString() == expected).ShouldBeTrue(op.ToString());
        Encoding.UTF8.GetByteCount(op.GetRawText()).ShouldBeInRange(1, 16384);
        s.Vm.WorldOperations.IsBusy.ShouldBeFalse();
    }

    [Test]
    [Arguments("javascript", false)]
    [Arguments("lua", false)]
    [Arguments("lua", true)]
    public async Task ActiveScriptCleansUpBeforeCancelOrDeadlineBecomesTerminal(string language, bool timeout)
    {
        await using var s = new McpEditorSession();
        await s.Open(scripts: true);
        using var release = new ManualResetEventSlim();
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var timer = await s.Ui.InvokeAsync(() =>
        {
            var t = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(1) };
            t.Tick += (_, _) =>
            {
                if (s.World.Tiles[0,0].Wall != 1) return;
                t.Stop();
                reached.TrySetResult();
                release.Wait(TimeSpan.FromSeconds(8));
            };
            t.Start();
            return t;
        });
        Guid id;
        var elapsed = Stopwatch.StartNew();
        try
        {
            var code = "draw.fillRegion(0,0,99,99,'wall',1,false,-1)\n" +
                (language == "lua" ? "for i=1,200 do tile.getWall(0,0) end" : "for(let i=0;i<200;i++) tile.getWall(0,0)");
            id = await s.Start("execute_script", Args(language, code));
            await reached.Task.WaitAsync(TimeSpan.FromSeconds(4));
            elapsed.Restart();
            if (timeout)
                await Task.Delay(ScriptProtocol.TimeoutMs + ScriptProtocol.DeadlineGraceMs + 100);
            else
                await s.Call(s.Observer, "cancel_operation", new() { ["operationId"] = id });
        }
        finally
        {
            release.Set();
            await s.Ui.InvokeAsync(timer.Stop);
        }
        var op = await s.Finish(id);
        TestContext.Current!.OutputWriter.WriteLine($"{language} {(timeout ? "deadline" : "cancel")} to terminal: {elapsed.ElapsedMilliseconds} ms");
        op.GetProperty("status").GetString().ShouldBe(timeout ? "failed" : "canceled");
        op.GetProperty("errorCode").GetString().ShouldBe(timeout ? "timeout" : null);
        op.GetProperty("partialChanges").GetBoolean().ShouldBeTrue();
        var changed = op.GetProperty("changedTiles").GetInt32();
        changed.ShouldBeInRange(1, 10000);
        s.World.Tiles.Cast<TEdit.Terraria.Tile>().Count(t => t.Wall == 1).ShouldBe(changed);
        s.Vm.WorldOperations.IsBusy.ShouldBeFalse();
        await s.Ui.InvokeAsync(async () =>
        {
            await s.Vm.UndoCommand.Execute().ToTask();
            s.World.Tiles.Cast<TEdit.Terraria.Tile>().ShouldNotContain(t => t.Wall == 1);
        }).Task.Unwrap();
    }

    [Test]
    public async Task ExpiredAndPreviousInstanceRequestsCannotRunAgain()
    {
        await using var s = new McpEditorSession();
        await s.Open(scripts: true);
        var args = Args("javascript", "draw.fillRegion(15,15,15,15,'wall',1,false,-1)");
        var id = await s.Start("execute_script", args);
        (await s.Finish(id)).GetProperty("status").GetString().ShouldBe("succeeded");
        var originalRequest = args["requestId"];
        args["requestId"] = Guid.CreateVersion7(DateTimeOffset.UtcNow.AddMinutes(-12));
        var expired = await s.Writer.CallToolAsync("execute_script", args);
        expired.StructuredContent!.Value.GetProperty("errorCode").GetString().ShouldBe("expired_request");
        var preferences = s.Host.Preferences;
        await s.Host.ApplyAsync(new());
        await s.Host.ApplyAsync(preferences);
        await using var reconnected = await s.Connect();
        args["requestId"] = originalRequest;
        var stale = await reconnected.CallToolAsync("execute_script", args);
        stale.StructuredContent!.Value.GetProperty("errorCode").GetString().ShouldBe("instance_changed");
        var gone = await reconnected.CallToolAsync("get_operation", new Dictionary<string,object?> { ["operationId"] = id });
        gone.StructuredContent!.Value.GetProperty("errorCode").GetString().ShouldBe("operation_not_found");
        s.Vm.UndoManager.CurrentIndex.ShouldBe(1);
    }

    [Test]
    [Arguments(false, true)]
    [Arguments(true, false)]
    public async Task ExecutionRequiresBothEditAndScriptPermission(bool edit, bool scripts)
    {
        await using var s = new McpEditorSession();
        await s.Open();
        await s.Host.ApplyAsync(s.Host.Preferences with { AllowEdits = edit, AllowScripts = scripts });
        await using var reader = await s.Connect();
        (await s.Call(reader, "get_status")).GetProperty("scriptExecution").GetBoolean().ShouldBeFalse();
        (await reader.ListToolsAsync()).ShouldNotContain(t => t.Name == "execute_script");
        var error = await Should.ThrowAsync<Exception>(() =>
            reader.CallToolAsync("execute_script", Args("lua", "log.print(1)")).AsTask());
        error.ShouldBeOfType<ModelContextProtocol.McpProtocolException>();
        error.Message.ShouldContain("execute_script", Case.Sensitive);
        s.Host.Operations.History().ShouldBeEmpty();
    }

    [Test]
    [Arguments("javascript")]
    [Arguments("lua")]
    public async Task OnlyAuditedGlobalsAreAvailable(string language)
    {
        await using var s = new McpEditorSession();
        await s.Open(scripts: true);
        string code = language == "lua"
            ? "log.print(tools==nil and world.title==nil and world.get~=nil and io==nil and os==nil and chests==nil and package==nil and debug==nil and tile.setType==nil)"
            : "log.print(typeof tools==='undefined' && typeof world.title==='undefined' && typeof world.get==='function' && typeof System==='undefined' && typeof require==='undefined' && typeof chests==='undefined' && typeof tile.setType==='undefined')";
        var op = await s.Finish(await s.Start("execute_script", Args(language, code)));
        op.GetProperty("script").GetProperty("log")[0].GetString().ShouldBe("True", StringCompareShould.IgnoreCase);
        var oversized = await s.Writer.CallToolAsync("execute_script", new Dictionary<string, object?>
        {
            ["source"] = new string('a', ScriptProtocol.SourceBytes + 1), ["language"] = language,
            ["instanceId"] = s.Host.Instance, ["worldId"] = Guid.NewGuid(), ["worldRevision"] = 0, ["requestId"] = Guid.CreateVersion7()
        });
        oversized.StructuredContent!.Value.GetProperty("errorCode").GetString().ShouldBe("invalid_source");
    }
}
