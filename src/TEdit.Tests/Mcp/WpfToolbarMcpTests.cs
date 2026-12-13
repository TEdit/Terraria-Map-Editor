using System.Reflection;
using System.Text.Json;
using System.Windows.Input;
using TEdit.Configuration;
using TEdit.Editor;
using TEdit.Editor.Clipboard;
using TEdit.Editor.Tools;
using TEdit.Terraria;
using TEdit.Terraria.Objects;
using TEdit.UI;
using TEdit.ViewModel;
using Shouldly;

namespace TEdit.Tests.Mcp;

[NotInParallel]
public class WpfToolbarMcpTests
{
    [Test]
    public async Task ReadOnlyMcpObservesAllElevenWpfToolbarTools()
    {
        // Keep the WPF undo cache under the test output. Bypass Current's file load
        // and auto-save subscription in this nonparallel production editor collection.
        AppDataPaths.IsPortable.ShouldBeTrue();
        var field = typeof(UserSettingsService).GetField("_current", BindingFlags.NonPublic | BindingFlags.Static)!;
        var previous = field.GetValue(null);
        field.SetValue(null, new UserSettings { Autosave = false });
        try
        {
            await using var s = new McpEditorSession();
            Array.Clear(s.World.Tiles);
            foreach (var (x, y) in new[] { (40, 40), (40, 39), (41, 40), (35, 40), (34, 40), (35, 41) })
                s.World.Tiles[x, y] = new Tile { Type = 1, IsActive = true };
            s.World.Tiles[45, 45] = new Tile { Type = 203, IsActive = true };
            await s.Open(edits: false, scripts: false);
            var status = await s.Call(s.Observer, "get_status");
            status.GetProperty("access").GetString().ShouldBe("inspect_only");
            status.GetProperty("scriptExecution").GetBoolean().ShouldBeFalse();
            await s.Ui.InvokeAsync(() => RegisterTools(s.Vm));
            await PaintAndSample(s);
            await SelectAndFill(s);
            await ShapeAndPurify(s);
            await PasteAndMoveSpawn(s);
            await PlaceAndInspectChest(s);
            await SampleWallMask(s);
        }
        finally
        {
            field.SetValue(null, previous);
        }
    }

    private static void RegisterTools(WorldViewModel vm)
    {
        if (App.Input.Registry.Actions.Count == 0) App.Input.Initialize();
        // ViewModelLocator creates its own world. Attach the same tools to the session's world instead.
        ITool[] tools = [new PasteTool(vm), new ArrowTool(vm), new SelectionTool(vm), new PickerTool(vm),
            new PencilTool(vm), new BrushTool(vm), new HammerAreaTool(vm), new FillTool(vm),
            new PointTool(vm), new SpriteTool2(vm), new MorphTool(vm)];
        foreach (var tool in tools) vm.Tools.Add(tool);
        vm.TilePicker.PaintMode = PaintMode.TileAndWall;
        vm.TilePicker.TileStyleActive = true;
        vm.TilePicker.WallStyleActive = false;
        vm.TilePicker.Tile = 1;
        vm.Brush.Shape = BrushShape.Square;
        vm.Brush.Width = vm.Brush.Height = 3;
    }

    private static void Stroke<T>(WorldViewModel vm, int x, int y, int? endX = null, int? endY = null,
        bool right = false) where T : ITool
    {
        vm.SetActiveTool(vm.Tools.OfType<T>().Single());
        vm.ActiveTool.ShouldBeOfType<T>();
        TileMouseState Down(int tx, int ty) => new()
        {
            Location = new(tx, ty),
            LeftButton = right ? MouseButtonState.Released : MouseButtonState.Pressed,
            RightButton = right ? MouseButtonState.Pressed : MouseButtonState.Released
        };
        vm.MouseDownTile(Down(x, y));
        if (endX.HasValue || endY.HasValue) vm.MouseMoveTile(Down(endX ?? x, endY ?? y));
        vm.MouseUpTile(new() { Location = new(endX ?? x, endY ?? y) });
    }

    private static async Task<JsonElement[]> Read(McpEditorSession s, int x, int y, int width = 1, int height = 1)
    {
        var region = await s.Call(s.Observer, "read_region", new()
        {
            ["x"] = x, ["y"] = y, ["width"] = width, ["height"] = height
        });
        var cells = region.GetProperty("snapshot").GetProperty("cells").EnumerateArray().ToArray();
        cells.Length.ShouldBe(width * height);
        return cells;
    }

    private static void ExpectTile(JsonElement cell, int id)
    {
        cell.GetProperty("active").GetBoolean().ShouldBeTrue();
        cell.GetProperty("tile").GetInt32().ShouldBe(id);
    }

    private static async Task PaintAndSample(McpEditorSession s)
    {
        foreach (var cell in await Read(s, 10, 10, 3)) cell.GetProperty("active").GetBoolean().ShouldBeFalse();
        await s.Ui.InvokeAsync(() => Stroke<PencilTool>(s.Vm, 10, 10, 12, 10));
        var stone = await Read(s, 10, 10, 3);
        foreach (var cell in stone) ExpectTile(cell, 1);

        // MCP exposes the tile, not transient picker state. Check both sides of sampling.
        await s.Ui.InvokeAsync(() =>
        {
            s.Vm.TilePicker.Tile = 2;
            Stroke<PickerTool>(s.Vm, 11, 10);
            s.Vm.TilePicker.Tile.ShouldBe(1);
        });
        (await Read(s, 10, 10, 3)).Select(c => c.GetRawText()).ShouldBe(stone.Select(c => c.GetRawText()));

        foreach (var cell in await Read(s, 19, 19, 3, 3)) cell.GetProperty("active").GetBoolean().ShouldBeFalse();
        await s.Ui.InvokeAsync(() => Stroke<BrushTool>(s.Vm, 20, 20));
        foreach (var cell in await Read(s, 19, 19, 3, 3)) ExpectTile(cell, 1);
    }

    private static async Task SelectAndFill(McpEditorSession s)
    {
        async Task<JsonElement> Selection() => (await s.Call(s.Observer, "get_selection")).GetProperty("snapshot");
        (await Selection()).GetProperty("isActive").GetBoolean().ShouldBeFalse();
        await s.Ui.InvokeAsync(() => Stroke<SelectionTool>(s.Vm, 30, 30, 32, 32));
        var selection = await Selection();
        selection.GetProperty("isActive").GetBoolean().ShouldBeTrue();
        selection.GetProperty("x").GetInt32().ShouldBe(30);
        selection.GetProperty("y").GetInt32().ShouldBe(30);
        selection.GetProperty("width").GetInt32().ShouldBe(3);
        selection.GetProperty("height").GetInt32().ShouldBe(3);

        foreach (var cell in await Read(s, 29, 29, 5, 5)) cell.GetProperty("wall").GetInt32().ShouldBe(0);
        await s.Ui.InvokeAsync(() =>
        {
            s.Vm.TilePicker.TileStyleActive = false;
            s.Vm.TilePicker.WallStyleActive = true;
            s.Vm.TilePicker.Wall = 2;
            Stroke<FillTool>(s.Vm, 31, 31);
        });
        var cells = await Read(s, 29, 29, 5, 5);
        for (int i = 0; i < cells.Length; i++)
        {
            bool border = i % 5 is 0 or 4 || i / 5 is 0 or 4;
            cells[i].GetProperty("wall").GetInt32().ShouldBe(border ? 0 : 2);
        }
        await s.Ui.InvokeAsync(() => Stroke<SelectionTool>(s.Vm, 31, 31, right: true));
        (await Selection()).GetProperty("isActive").GetBoolean().ShouldBeFalse();
    }

    private static async Task ShapeAndPurify(McpEditorSession s)
    {
        foreach (var (x, expected) in new[] { (40, BrickStyle.SlopeBottomLeft), (35, BrickStyle.SlopeTopRight) })
        {
            var original = (await Read(s, x, 40)).Single();
            ExpectTile(original, 1);
            original.GetProperty("brickStyle").GetString().ShouldBe("Full");
            await s.Ui.InvokeAsync(() =>
            {
                s.Vm.Brush.Width = s.Vm.Brush.Height = 1;
                Stroke<HammerAreaTool>(s.Vm, x, 40);
            });
            (await Read(s, x, 40)).Single().GetProperty("brickStyle").GetString().ShouldBe(expected.ToString());
        }
        ExpectTile((await Read(s, 45, 45)).Single(), 203);
        await s.Ui.InvokeAsync(() =>
        {
            s.Vm.MorphToolOptions.TargetBiome = "Purify";
            s.Vm.MorphToolOptions.EnableMoss = false;
            Stroke<MorphTool>(s.Vm, 45, 45);
        });
        ExpectTile((await Read(s, 45, 45)).Single(), 1);
    }

    private static async Task PasteAndMoveSpawn(McpEditorSession s)
    {
        foreach (var cell in await Read(s, 50, 50, 2)) cell.GetProperty("wall").GetInt32().ShouldBe(0);
        await s.Ui.InvokeAsync(() =>
        {
            var buffer = new ClipboardBuffer(new(2, 1));
            buffer.Tiles[0, 0].Wall = 3;
            buffer.Tiles[1, 0].Wall = 4;
            s.Vm.Clipboard.Buffer = new ClipboardBufferPreview(buffer);
            s.Vm.Clipboard.InstantPaste = false;
            Stroke<PasteTool>(s.Vm, 50, 50);
            s.Vm.IsPasteFloating.ShouldBeTrue();
        });
        foreach (var cell in await Read(s, 50, 50, 2)) cell.GetProperty("wall").GetInt32().ShouldBe(0);
        await s.Ui.InvokeAsync(() => s.Vm.ActiveTool.AcceptPaste());
        (await Read(s, 50, 50, 2)).Select(cell => cell.GetProperty("wall").GetInt32()).ShouldBe(new[] { 3, 4 });

        var before = (await s.Call(s.Observer, "get_world_info")).GetProperty("snapshot");
        before.GetProperty("spawnX").GetInt32().ShouldBe(50);
        before.GetProperty("spawnY").GetInt32().ShouldBe(30);
        await s.Ui.InvokeAsync(() =>
        {
            s.Vm.SelectedPoint = "Spawn";
            Stroke<PointTool>(s.Vm, 60, 60);
        });
        var after = (await s.Call(s.Observer, "get_world_info")).GetProperty("snapshot");
        after.GetProperty("spawnX").GetInt32().ShouldBe(60);
        after.GetProperty("spawnY").GetInt32().ShouldBe(60);
    }

    private static async Task PlaceAndInspectChest(McpEditorSession s)
    {
        foreach (var cell in await Read(s, 70, 70, 2, 2)) cell.GetProperty("active").GetBoolean().ShouldBeFalse();
        await s.Ui.InvokeAsync(() =>
        {
            var style = WorldConfiguration.Sprites2.First(sheet => sheet.Tile == 21).Styles.First(item => item.Style == 0);
            s.Vm.SelectedSpriteItem = new SpriteItemPreview
            {
                Tile = style.Tile, Style = style.Style, UV = style.UV, SizeTiles = style.SizeTiles,
                SizePixelsInterval = style.SizePixelsInterval, SizeTexture = style.SizeTexture
            };
            Stroke<SpriteTool2>(s.Vm, 70, 70);
            s.Vm.SelectedTabIndex.ShouldBe((int)SidebarTab.Sprites);
        });
        var chest = await Read(s, 70, 70, 2, 2);
        for (int i = 0; i < chest.Length; i++)
        {
            ExpectTile(chest[i], 21);
            chest[i].GetProperty("frameU").GetInt32().ShouldBe(18 * (i % 2));
            chest[i].GetProperty("frameV").GetInt32().ShouldBe(18 * (i / 2));
        }
        await s.Ui.InvokeAsync(() =>
        {
            s.Vm.SelectedChest.ShouldBeNull();
            Stroke<ArrowTool>(s.Vm, 65, 65, 70, 70, right: true);
            s.Vm.SelectedChest.ShouldNotBeNull();
            s.Vm.SelectedChest.X.ShouldBe(70);
            s.Vm.SelectedChest.Y.ShouldBe(70);
        });
        (await Read(s, 70, 70, 2, 2)).Select(c => c.GetRawText()).ShouldBe(chest.Select(c => c.GetRawText()));
    }

    private static async Task SampleWallMask(McpEditorSession s)
    {
        var original = (await Read(s, 31, 31)).Single();
        original.GetProperty("wall").GetInt32().ShouldBe(2);
        await s.Ui.InvokeAsync(() =>
        {
            var mask = s.Vm.MaskSettings;
            mask.AllMasksOff.ShouldBeTrue();
            try
            {
                Stroke<PickerTool>(s.Vm, 31, 31, right: true);
                mask.MaskPreset.ShouldBe(MaskPreset.Custom);
                mask.WallMaskMode.ShouldBe(MaskMode.Match);
                mask.WallMaskValue.ShouldBe(2);
            }
            finally
            {
                mask.ClearAll();
            }
        });
        (await Read(s, 31, 31)).Single().GetRawText().ShouldBe(original.GetRawText());
    }
}
