using System.IO;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using TEdit.Terraria;
using Xunit;

namespace TEdit.Tests.Mcp;

// Compiled by both test projects. The hosts provide only editor UI actions, never tool implementations.
internal sealed class DesktopParity(McpClient client, CancellationToken token, Action<string> report)
{
    private static readonly string[] Inventory =
    [
        "cancel_operation", "capture_world_region", "dismiss_editor_prompt", "draw_ellipse", "draw_line",
        "draw_rectangle", "execute_script", "fill_region", "get_api_reference", "get_map_view", "get_operation",
        "get_script_reference", "get_selection", "get_status", "get_world_info", "load_world", "place_sprite",
        "read_region", "search_metadata", "set_map_view", "set_map_view_option"
    ];

    private async Task<JsonElement> Call(string name, Dictionary<string, object?>? args = null, string? error = null)
    {
        var result = await client.CallToolAsync(name, args, cancellationToken: token);
        var body = result.StructuredContent!.Value;
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        Assert.True(JsonElement.DeepEquals(body, JsonSerializer.Deserialize<JsonElement>(text)));
        var actual = body.GetProperty("errorCode").GetString();
        Assert.True(error == actual, $"{name}: expected {error ?? "success"}, got {actual ?? "success"}");
        Assert.Equal(error != null, result.IsError == true);
        return body.GetProperty("data");
    }

    private async Task InventoryAsync()
    {
        var tools = await client.ListToolsAsync(cancellationToken: token);
        Assert.Equal(Inventory, tools.Select(t => t.Name).Order(StringComparer.Ordinal).ToArray());
        foreach (var tool in tools.OrderBy(t => t.Name, StringComparer.Ordinal))
        {
            var spec = tool.ProtocolTool;
            Assert.Equal("object", spec.InputSchema.GetProperty("type").GetString());
            if (tool.Name == "capture_world_region") Assert.Null(spec.OutputSchema);
            else Assert.Equal("object", spec.OutputSchema!.Value.GetProperty("type").GetString());
            // Only public schema data is reported. Profiles, endpoints and transient IDs stay private.
            report("MCP schema " + JsonSerializer.Serialize(new { spec.Name, spec.InputSchema, spec.OutputSchema, spec.Annotations }));
        }
    }

    public async Task InspectOnlyAsync()
    {
        var status = await Call("get_status");
        Assert.Equal("inspect_only", status.GetProperty("access").GetString());
        Assert.False(status.GetProperty("scriptExecution").GetBoolean());
        var tools = await client.ListToolsAsync(cancellationToken: token);
        string[] restricted = ["draw_ellipse", "draw_line", "draw_rectangle", "fill_region", "place_sprite",
            "get_script_reference", "execute_script"];
        Assert.Equal(Inventory.Except(restricted).ToArray(), tools.Select(t => t.Name).Order(StringComparer.Ordinal).ToArray());
        await Call("dismiss_editor_prompt", new() { ["promptId"] = Guid.NewGuid() }, "editing_disabled");
        await Call("set_map_view", new() { ["x"] = 10, ["y"] = 10, ["zoom"] = 1 }, "editing_disabled");
        await Call("set_map_view_option", new() { ["option"] = "grid", ["enabled"] = true }, "editing_disabled");
        await Call("load_world", new() { ["path"] = "ignored.wld" }, "editing_disabled");
    }

    public async Task ExerciseAsync(DirectoryInfo folder, Func<Task> showPrompt, Func<Task> select, Func<Task> undo,
        Func<bool, Task> paste)
    {
        await InventoryAsync();
        var status = await Call("get_status");
        Assert.True(status.GetProperty("scriptExecution").GetBoolean());
        Assert.Equal("drawing", status.GetProperty("access").GetString());
        Assert.Equal("client_profile", status.GetProperty("connectionMode").GetString());
        Assert.Empty(status.GetProperty("pendingPrompts").EnumerateArray());
        await showPrompt();
        var prompt = Assert.Single((await Call("get_status")).GetProperty("pendingPrompts").EnumerateArray());
        Assert.Equal("world_load_confirmation", prompt.GetProperty("kind").GetString());
        var promptId = new Dictionary<string, object?> { ["promptId"] = prompt.GetProperty("id").GetGuid() };
        Assert.True((await Call("dismiss_editor_prompt", promptId)).GetProperty("dismissed").GetBoolean());
        Assert.Empty((await Call("get_status")).GetProperty("pendingPrompts").EnumerateArray());
        await Call("dismiss_editor_prompt", promptId, "prompt_not_found");

        var path = Path.Combine(folder.FullName, $"parity-{Guid.NewGuid():N}.wld");
        var world = new World(100, 100, "MCP parity", seed: 42)
        {
            Version = 279, Tiles = new Tile[100, 100], GroundLevel = 35, RockLevel = 50,
            SpawnX = 50, SpawnY = 30, BottomWorld = 1600, RightWorld = 1600,
            WorldGUID = Guid.Parse("402afef0-de7c-454b-87d9-1b8a7d5ea42e")
        };
        world.Tiles[0, 0].IsActive = true;
        world.Tiles[0, 0].Type = 1;
        await Call("load_world", new() { ["path"] = path }, "invalid_world_path");
        await World.SaveAsync(world, path, incrementRevision: false);
        var backup = path + ".bak";
        File.Copy(path, backup);
        Assert.True((await Call("load_world", new() { ["path"] = path })).GetProperty("loaded").GetBoolean());
        var size = (await Call("get_world_info")).GetProperty("snapshot");
        Assert.Equal(100, size.GetProperty("width").GetInt32());
        Assert.Equal(100, size.GetProperty("height").GetInt32());
        Assert.Equal(50, size.GetProperty("spawnX").GetInt32());
        Assert.Equal(30, size.GetProperty("spawnY").GetInt32());
        Assert.Equal(1, (await Region(0, 0))[0].GetProperty("tile").GetInt32());
        await select();
        var selection = (await Call("get_selection")).GetProperty("snapshot");
        Assert.True(selection.GetProperty("isActive").GetBoolean());
        Assert.Equal(10, selection.GetProperty("x").GetInt32());
        Assert.Equal(10, selection.GetProperty("y").GetInt32());
        Assert.Equal(8, selection.GetProperty("width").GetInt32());
        Assert.Equal(8, selection.GetProperty("height").GetInt32());
        await Call("read_region", new() { ["x"] = 0, ["y"] = 0, ["width"] = 9, ["height"] = 8 }, "invalid_region");
        foreach (var kind in new[] { "tile", "wall", "item" })
        {
            var page = await Call("search_metadata", new() { ["kind"] = kind, ["limit"] = 2 });
            Assert.Equal(2, page.GetProperty("nextOffset").GetInt32());
            Assert.Equal(2, page.GetProperty("items").GetArrayLength());
        }
        await Call("search_metadata", new() { ["kind"] = "invalid" }, "invalid_kind");
        var api = await Call("get_api_reference", new() { ["module"] = "draw" });
        Assert.Contains(api.GetProperty("items").EnumerateArray(), row => row.GetProperty("signature").GetString()!.Contains("line"));
        await Call("get_api_reference", new() { ["limit"] = 17 }, "invalid_page");
        await Call("get_operation", new() { ["operationId"] = Guid.NewGuid() }, "operation_not_found");
        await Call("cancel_operation", new() { ["operationId"] = Guid.NewGuid() }, "operation_not_found");

        // The real GPU tests cover successful camera calls and PNG capture. Check error paths without a viewport.
        await Call("get_map_view", error: "view_unavailable");
        await Call("set_map_view", new() { ["x"] = 1, ["y"] = 1, ["zoom"] = 65 }, "invalid_view");
        await Call("set_map_view_option", new() { ["option"] = "unknown", ["enabled"] = true }, "invalid_view_option");
        await Call("capture_world_region", new() { ["x"] = 0, ["y"] = 0, ["width"] = 129, ["height"] = 1 }, "invalid_region");
        foreach (bool enabled in new[] { false, true })
        {
            var result = await Call("set_map_view_option", new() { ["option"] = "grid", ["enabled"] = enabled });
            Assert.Equal(enabled, result.GetProperty("snapshot").GetProperty("enabled").GetBoolean());
        }

        Dictionary<string, object?> Shape() => new()
        {
            ["x"] = 10, ["y"] = 10, ["endX"] = 13, ["endY"] = 13, ["layer"] = "tile", ["material"] = 1,
            ["selectionOnly"] = true, ["matchId"] = -1, ["thickness"] = 1, ["filled"] = false
        };
        await Edit("draw_rectangle", Shape(), 12, 1, undo);
        await Edit("draw_ellipse", Shape(), 8, 1, undo);
        var line = Shape();
        line.Remove("filled");
        line["endY"] = 10;
        await Edit("draw_line", line, 4, 1, undo);
        var fill = Shape();
        fill.Remove("filled");
        fill.Remove("thickness");
        await Edit("fill_region", fill, 16, 1, undo);
        await Edit("place_sprite", new() { ["x"] = 10, ["y"] = 10, ["tileId"] = 337,
            ["style"] = 0, ["selectionOnly"] = true }, 6, 337, undo);
        var stale = Shape();
        await Identify(stale);
        stale["worldRevision"] = -1L;
        var rejected = await Finish((await Call("draw_rectangle", stale)).GetProperty("id").GetGuid());
        Assert.Equal("failed", rejected.GetProperty("status").GetString());
        Assert.Equal("stale_world", rejected.GetProperty("errorCode").GetString());
        Assert.Equal(0, rejected.GetProperty("changedTiles").GetInt32());
        foreach (var language in new[] { "javascript", "lua" })
        {
            var reference = await Call("get_script_reference", new() { ["language"] = language });
            Assert.NotEmpty(reference.GetProperty("functions").EnumerateArray());
            var script = reference.GetProperty("examples").GetProperty("compose").GetString();
            await Edit("execute_script", new() { ["language"] = language, ["source"] = script }, 25, 1, undo);
        }
        await Call("get_script_reference", new() { ["language"] = "invalid" }, "invalid_language");
        var cancel = new Dictionary<string, object?>
        {
            ["language"] = "javascript",
            ["source"] = "for (let n = 0; n < 2000; n++) tile.getWall(10, 10);"
        };
        await Identify(cancel);
        await Call("execute_script", new(cancel) { ["language"] = "invalid" }, "invalid_language");
        await Call("execute_script", new(cancel) { ["source"] = "" }, "invalid_source");
        await Call("execute_script", new(cancel) { ["instanceId"] = Guid.NewGuid() }, "instance_changed");
        var id = (await Call("execute_script", cancel)).GetProperty("id").GetGuid();
        var pending = await Call("cancel_operation", new() { ["operationId"] = id });
        Assert.Equal("cancel_requested", pending.GetProperty("status").GetString());
        Assert.Equal("canceled", (await Finish(id)).GetProperty("status").GetString());
        var original = await Region(10, 10);
        await paste(true);
        try
        {
            Assert.True(JsonElement.DeepEquals(original, await Region(10, 10)));
            Assert.Equal(100, (await Call("get_world_info")).GetProperty("snapshot").GetProperty("width").GetInt32());
        }
        finally { await paste(false); }
        Assert.True(File.ReadAllBytes(backup).SequenceEqual(File.ReadAllBytes(path)));
    }

    private async Task<JsonElement> Region(int x, int y) =>
        (await Call("read_region", new() { ["x"] = x, ["y"] = y, ["width"] = 8, ["height"] = 8 }))
        .GetProperty("snapshot").GetProperty("cells");

    private async Task Identify(Dictionary<string, object?> args)
    {
        var status = await Call("get_status");
        var revision = status.GetProperty("world");
        args["instanceId"] = status.GetProperty("instanceId").GetGuid();
        args["requestId"] = status.GetProperty("nextRequestId").GetGuid();
        args["worldId"] = revision.GetProperty("worldId").GetGuid();
        args["worldRevision"] = revision.GetProperty("revision").GetInt64();
    }

    private async Task<JsonElement> Finish(Guid id)
    {
        while (true)
        {
            var op = await Call("get_operation", new() { ["operationId"] = id });
            if (op.GetProperty("status").GetString() is not ("running" or "cancel_requested")) return op;
            await Task.Delay(10, token);
        }
    }

    private async Task Edit(string tool, Dictionary<string, object?> args, int count, int tile, Func<Task> undo)
    {
        var before = await Region(10, 10);
        await Identify(args);
        var id = (await Call(tool, args)).GetProperty("id").GetGuid();
        var result = await Finish(id);
        Assert.True(result.GetProperty("status").GetString() == "succeeded", $"{tool}: {result.GetProperty("errorCode")}");
        Assert.Equal(count, result.GetProperty("changedTiles").GetInt32());
        Assert.Equal(id, (await Call(tool, args)).GetProperty("id").GetGuid());
        var after = await Region(10, 10);
        int changed = after.EnumerateArray().Count(cell =>
            cell.GetProperty("active").GetBoolean() && cell.GetProperty("tile").GetInt32() == tile);
        if (tool == "execute_script")
        {
            Assert.Equal("1", Assert.Single(result.GetProperty("script").GetProperty("log").EnumerateArray()).GetString());
            Assert.Equal(9, after.EnumerateArray().Count(c => c.GetProperty("wall").GetInt32() == 1));
            Assert.Equal(16, changed);
        }
        else Assert.Equal(count, changed);
        args["worldRevision"] = -1L;
        await Call(tool, args, "payload_conflict");
        await undo();
        Assert.True(JsonElement.DeepEquals(before, await Region(10, 10)), $"{tool} was not undone in one step.");
        report($"MCP edit {tool} applied {count} changes and restored 64 cells.");
    }
}
