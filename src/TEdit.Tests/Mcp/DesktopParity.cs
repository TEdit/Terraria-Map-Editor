using System.IO;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using TEdit.Terraria;
using Shouldly;

namespace TEdit.Tests.Mcp;

// Compiled by both test projects. The hosts provide only editor UI actions, never tool implementations.
internal sealed class DesktopParity(McpClient client, CancellationToken token, Action<string> report)
{
    private static readonly string[] Inventory =
    [
        "cancel_operation", "capture_world_region", "dismiss_editor_prompt", "draw_ellipse", "draw_line",
        "draw_rectangle", "execute_script", "fill_region", "get_api_reference", "get_map_view", "get_operation",
        "get_script_reference", "get_selection", "get_status", "get_world_info", "load_world", "place_sprite",
        "read_region", "redo", "save_world", "search_metadata", "set_map_view", "set_map_view_option", "undo"
    ];

    private async Task<JsonElement> Call(string name, Dictionary<string, object?>? args = null, string? error = null)
    {
        var result = await client.CallToolAsync(name, args, cancellationToken: token);
        var body = result.StructuredContent!.Value;
        var text = result.Content.ShouldHaveSingleItem().ShouldBeOfType<TextContentBlock>().Text;
        JsonElement.DeepEquals(body, JsonSerializer.Deserialize<JsonElement>(text)).ShouldBeTrue();
        var actual = body.GetProperty("errorCode").GetString();
        (error == actual).ShouldBeTrue($"{name}: expected {error ?? "success"}, got {actual ?? "success"}");
        (result.IsError == true).ShouldBe(error != null);
        return body.GetProperty("data");
    }

    private async Task InventoryAsync()
    {
        var tools = await client.ListToolsAsync(cancellationToken: token);
        tools.Select(t => t.Name).Order(StringComparer.Ordinal).ToArray().ShouldBe(Inventory);
        foreach (var tool in tools.OrderBy(t => t.Name, StringComparer.Ordinal))
        {
            var spec = tool.ProtocolTool;
            spec.InputSchema.GetProperty("type").GetString().ShouldBe("object");
            if (tool.Name == "capture_world_region") spec.OutputSchema.ShouldBeNull();
            else spec.OutputSchema!.Value.GetProperty("type").GetString().ShouldBe("object");
            // Only public schema data is reported. Profiles, endpoints and transient IDs stay private.
            report("MCP schema " + JsonSerializer.Serialize(new { spec.Name, spec.InputSchema, spec.OutputSchema, spec.Annotations }));
        }
    }

    public async Task InspectOnlyAsync()
    {
        var status = await Call("get_status");
        status.GetProperty("access").GetString().ShouldBe("inspect_only");
        status.GetProperty("scriptExecution").GetBoolean().ShouldBeFalse();
        var tools = await client.ListToolsAsync(cancellationToken: token);
        string[] restricted = ["draw_ellipse", "draw_line", "draw_rectangle", "fill_region", "place_sprite",
            "get_script_reference", "execute_script", "save_world", "undo", "redo"];
        tools.Select(t => t.Name).Order(StringComparer.Ordinal).ToArray().ShouldBe(Inventory.Except(restricted).ToArray());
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
        status.GetProperty("scriptExecution").GetBoolean().ShouldBeTrue();
        status.GetProperty("access").GetString().ShouldBe("drawing");
        status.GetProperty("connectionMode").GetString().ShouldBe("client_profile");
        status.GetProperty("pendingPrompts").EnumerateArray().ShouldBeEmpty();
        await showPrompt();
        var prompt = (await Call("get_status")).GetProperty("pendingPrompts").EnumerateArray().ShouldHaveSingleItem();
        prompt.GetProperty("kind").GetString().ShouldBe("world_load_confirmation");
        var promptId = new Dictionary<string, object?> { ["promptId"] = prompt.GetProperty("id").GetGuid() };
        (await Call("dismiss_editor_prompt", promptId)).GetProperty("dismissed").GetBoolean().ShouldBeTrue();
        (await Call("get_status")).GetProperty("pendingPrompts").EnumerateArray().ShouldBeEmpty();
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
        (await Call("load_world", new() { ["path"] = path })).GetProperty("loaded").GetBoolean().ShouldBeTrue();
        var size = (await Call("get_world_info")).GetProperty("snapshot");
        size.GetProperty("width").GetInt32().ShouldBe(100);
        size.GetProperty("height").GetInt32().ShouldBe(100);
        size.GetProperty("spawnX").GetInt32().ShouldBe(50);
        size.GetProperty("spawnY").GetInt32().ShouldBe(30);
        (await Region(0, 0))[0].GetProperty("tile").GetInt32().ShouldBe(1);
        await select();
        var selection = (await Call("get_selection")).GetProperty("snapshot");
        selection.GetProperty("isActive").GetBoolean().ShouldBeTrue();
        selection.GetProperty("x").GetInt32().ShouldBe(10);
        selection.GetProperty("y").GetInt32().ShouldBe(10);
        selection.GetProperty("width").GetInt32().ShouldBe(8);
        selection.GetProperty("height").GetInt32().ShouldBe(8);
        await Call("read_region", new() { ["x"] = 0, ["y"] = 0, ["width"] = 9, ["height"] = 8 }, "invalid_region");
        foreach (var kind in new[] { "tile", "wall", "item" })
        {
            var page = await Call("search_metadata", new() { ["kind"] = kind, ["limit"] = 2 });
            page.GetProperty("nextOffset").GetInt32().ShouldBe(2);
            page.GetProperty("items").GetArrayLength().ShouldBe(2);
        }
        await Call("search_metadata", new() { ["kind"] = "invalid" }, "invalid_kind");
        var api = await Call("get_api_reference", new() { ["module"] = "draw" });
        api.GetProperty("items").EnumerateArray().ShouldContain(row => row.GetProperty("signature").GetString()!.Contains("line"));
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
            result.GetProperty("snapshot").GetProperty("enabled").GetBoolean().ShouldBe(enabled);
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
        rejected.GetProperty("status").GetString().ShouldBe("failed");
        rejected.GetProperty("errorCode").GetString().ShouldBe("stale_world");
        rejected.GetProperty("changedTiles").GetInt32().ShouldBe(0);
        foreach (var language in new[] { "javascript", "lua" })
        {
            var reference = await Call("get_script_reference", new() { ["language"] = language });
            reference.GetProperty("functions").EnumerateArray().ShouldNotBeEmpty();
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
        pending.GetProperty("status").GetString().ShouldBe("cancel_requested");
        (await Finish(id)).GetProperty("status").GetString().ShouldBe("canceled");
        var original = await Region(10, 10);
        await paste(true);
        try
        {
            JsonElement.DeepEquals(original, await Region(10, 10)).ShouldBeTrue();
            (await Call("get_world_info")).GetProperty("snapshot").GetProperty("width").GetInt32().ShouldBe(100);
        }
        finally { await paste(false); }
        File.ReadAllBytes(backup).SequenceEqual(File.ReadAllBytes(path)).ShouldBeTrue();
        await HistoryAndSaveAsync(path, backup);
    }

    private async Task HistoryAndSaveAsync(string path, string original)
    {
        var before = await Region(10, 10);
        await Command("fill_region", changed: 16, args: new()
        {
            ["x"] = 10, ["y"] = 10, ["endX"] = 13, ["endY"] = 13, ["layer"] = "tile", ["material"] = 1,
            ["selectionOnly"] = false, ["matchId"] = -1
        });
        var after = await Region(10, 10);
        JsonElement.DeepEquals(before, after).ShouldBeFalse();
        await Command("redo", error: "nothing_to_redo");
        await Command("undo", changed: 16);
        JsonElement.DeepEquals(before, await Region(10, 10)).ShouldBeTrue();

        // Neither history command writes the file.
        File.ReadAllBytes(original).SequenceEqual(File.ReadAllBytes(path)).ShouldBeTrue();

        // A retried request must not run a second time.
        Dictionary<string, object?> redo = [];
        await Identify(redo);
        var id = (await Call("redo", redo)).GetProperty("id").GetGuid();
        (await Finish(id)).GetProperty("changedTiles").GetInt32().ShouldBe(16);
        (await Call("redo", redo)).GetProperty("id").GetGuid().ShouldBe(id);
        Content(await Region(10, 10)).ShouldBe(Content(after));

        Dictionary<string, object?> stale = [];
        await Identify(stale);
        stale["worldRevision"] = -1L;
        (await Finish((await Call("save_world", stale)).GetProperty("id").GetGuid()))
            .GetProperty("errorCode").GetString().ShouldBe("stale_world");
        File.ReadAllBytes(original).SequenceEqual(File.ReadAllBytes(path)).ShouldBeTrue();

        await Command("load_world", error: "unsaved_changes", args: new() { ["path"] = path }, operation: false);
        await Command("save_world");
        File.ReadAllBytes(path + ".TEdit").SequenceEqual(File.ReadAllBytes(original)).ShouldBeTrue();
        var (saved, failure) = await World.LoadWorldAsync(path);
        failure.ShouldBeNull();
        for (int x = 0; x < 100; x++)
        for (int y = 0; y < 100; y++)
        {
            bool filled = x is >= 10 and <= 13 && y is >= 10 and <= 13 || x == 0 && y == 0;
            saved.Tiles[x, y].IsActive.ShouldBe(filled, $"({x}, {y})");
            if (filled) saved.Tiles[x, y].Type.ShouldBe((ushort)1);
        }

        // A file changed by another program is never overwritten.
        await Command("undo", changed: 16);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddHours(1));
        var external = File.ReadAllBytes(path);
        await Command("save_world", error: "file_changed");
        File.ReadAllBytes(path).SequenceEqual(external).ShouldBeTrue();

        // Returning to the saved step leaves no unsaved changes, so another load is allowed.
        await Command("redo", changed: 16);
        await Command("load_world", args: new() { ["path"] = path }, operation: false);
        Content(await Region(10, 10)).ShouldBe(Content(after));
        await Command("undo", error: "nothing_to_undo");

        // A different edit after undo takes the position of the saved one, but it is not saved.
        Dictionary<string, object?> Fill(int material) => new()
        {
            ["x"] = 30, ["y"] = 30, ["endX"] = 31, ["endY"] = 30, ["layer"] = "tile", ["material"] = material,
            ["selectionOnly"] = false, ["matchId"] = -1
        };
        await Command("fill_region", changed: 2, args: Fill(1));
        await Command("save_world");
        await Command("undo", changed: 2);
        await Command("fill_region", changed: 2, args: Fill(2));
        await Command("load_world", error: "unsaved_changes", args: new() { ["path"] = path }, operation: false);
    }

    // History restores the unused frame of an unframed tile as 0 instead of -1.
    private static string[] Content(JsonElement cells) => cells.EnumerateArray().Select(c =>
        $"{c.GetProperty("active")} {c.GetProperty("tile")} {c.GetProperty("wall")} {c.GetProperty("liquid")}").ToArray();

    private async Task Command(string tool, string? error = null, int changed = 0,
        Dictionary<string, object?>? args = null, bool operation = true)
    {
        args ??= [];
        if (!operation) { await Call(tool, args, error); return; }
        await Identify(args);
        var result = await Finish((await Call(tool, args)).GetProperty("id").GetGuid());
        (result.GetProperty("errorCode").GetString() == error).ShouldBeTrue($"{tool}: {result}");
        result.GetProperty("status").GetString().ShouldBe(error == null ? "succeeded" : "failed");
        result.GetProperty("changedTiles").GetInt32().ShouldBe(changed);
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
        (result.GetProperty("status").GetString() == "succeeded").ShouldBeTrue($"{tool}: {result.GetProperty("errorCode")}");
        result.GetProperty("changedTiles").GetInt32().ShouldBe(count);
        (await Call(tool, args)).GetProperty("id").GetGuid().ShouldBe(id);
        var after = await Region(10, 10);
        int changed = after.EnumerateArray().Count(cell =>
            cell.GetProperty("active").GetBoolean() && cell.GetProperty("tile").GetInt32() == tile);
        if (tool == "execute_script")
        {
            result.GetProperty("script").GetProperty("log").EnumerateArray().ShouldHaveSingleItem().GetString().ShouldBe("1");
            after.EnumerateArray().Count(c => c.GetProperty("wall").GetInt32() == 1).ShouldBe(9);
            changed.ShouldBe(16);
        }
        else changed.ShouldBe(count);
        args["worldRevision"] = -1L;
        await Call(tool, args, "payload_conflict");
        await undo();
        JsonElement.DeepEquals(before, await Region(10, 10)).ShouldBeTrue($"{tool} was not undone in one step.");
        report($"MCP edit {tool} applied {count} changes and restored 64 cells.");
    }
}
