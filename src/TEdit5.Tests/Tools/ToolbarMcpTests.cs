using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using TEdit.Editor;
using TEdit.Editor.Clipboard;
using TEdit.Mcp;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit.ViewModel;
using TEdit5.Editor;
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit5.Views.Tools;

namespace TEdit5.Tests.Tools;

public class ToolbarMcpTests
{
    // Active registrations, in order, from TEdit/ViewModel/ViewModelLocator.cs.
    private static readonly string[] WpfTools =
        ["Paste", "Arrow", "Selection", "Picker", "Pencil", "Brush", "Hammer", "Fill", "Point", "Sprite2", "Morph"];

    [AvaloniaFact]
    public async Task RegisteredToolbarEditsAreVisibleToAnInspectOnlyClient()
    {
        var app = Assert.IsType<App>(Application.Current);
        Assert.False(app.Services.GetRequiredService<EditorPreferences>().Persist);
        var tools = app.Services.GetRequiredService<ToolSelectionViewModel>();
        Assert.Equal(WpfTools, tools.Slots.Select(slot => slot.Name));
        Assert.Equal(WpfTools.Order(), tools.Tools.Select(tool => tool.Name).Order());
        using var model = new MainWindowViewModel(new DocumentService(), tools, new EditorPreferences());
        var world = new World(100, 100, nameof(ToolbarMcpTests), 42)
        {
            Version = WorldConfiguration.CompatibleVersion, Tiles = new Tile[100, 100], SpawnX = 50, SpawnY = 30
        };
        foreach (var (x, y) in new[] { (40, 40), (40, 39), (41, 40), (35, 40), (34, 40), (35, 41) })
            world.Tiles[x, y] = new Tile { Type = 1, IsActive = true };
        world.Tiles[45, 45] = new Tile { Type = 203, IsActive = true };
        var doc = new DocumentViewModel(world, tools, tools.TilePicker);
        model.ReplaceDocument(doc);

        // A unit-scale input surface keeps camera and GPU dependencies out of the test.
        // Real pointer events enter the same IMouseTool methods as the desktop viewport.
        var surface = new Border { Width = 100, Height = 100, Background = Brushes.Transparent };
        var rail = new ToolSelectorView { Width = 40 };
        var context = new ContextStripView();
        var window = new Window
        {
            Width = 1200, Height = 520, DataContext = tools,
            Content = new StackPanel { Children =
            {
                context, new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Children = { rail, surface } }
            } }
        };
        surface.PointerPressed += (_, e) => tools.ActiveTool!.Press(doc.WorldEditor, e.GetCurrentPoint(surface), e.GetPosition(surface));
        surface.PointerMoved += (_, e) => tools.ActiveTool!.Move(doc.WorldEditor, e.GetCurrentPoint(surface), e.GetPosition(surface));
        surface.PointerReleased += (_, e) => tools.ActiveTool!.Release(doc.WorldEditor, e.GetCurrentPoint(surface), e.GetPosition(surface));

        var folder = Directory.CreateTempSubdirectory(nameof(ToolbarMcpTests));
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        try
        {
            window.Show();
            window.UpdateLayout();
            var buttons = rail.GetVisualDescendants().OfType<Button>().ToArray();
            Assert.Equal(WpfTools, buttons.Select(b => Assert.IsAssignableFrom<IMouseTool>(b.CommandParameter).Name));
            Assert.All(buttons, b =>
            {
                Assert.True(b.IsEffectivelyEnabled && b.IsEffectivelyVisible);
                Assert.NotNull(Assert.IsType<PathIcon>(b.Content).Data);
                Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(b)));
            });
            void Click(Control control)
            {
                window.UpdateLayout();
                var center = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
                window.MouseMove(center);
                window.MouseDown(center, MouseButton.Left);
                window.MouseUp(center, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
            }
            var used = new HashSet<string>();
            void Choose(string name)
            {
                var button = buttons.Single(b => ((IMouseTool)b.CommandParameter!).Name == name);
                Click(button);
                used.Add(name);
                if (name == "Paste") Assert.NotNull(doc.Paste);
                else
                {
                    Assert.Same(button.CommandParameter, tools.ActiveTool);
                    Assert.Contains("active", button.Classes);
                }
            }
            void Stroke(int x, int y, int? endX = null, int? endY = null, MouseButton button = MouseButton.Left)
            {
                Point At(int a, int b) => surface.TranslatePoint(new Point(a, b), window)!.Value;
                window.MouseMove(At(x, y));
                window.MouseDown(At(x, y), button);
                if (endX != null) window.MouseMove(At(endX.Value, endY!.Value), RawInputModifiers.LeftMouseButton);
                window.MouseUp(At(endX ?? x, endY ?? y), button);
                Dispatcher.UIThread.RunJobs();
            }

            await using var service = new McpServerService(model, folder.FullName);
            using var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            await service.ApplyAsync(new(true, port, AllowEdits: false));
            Assert.Equal(HostState.Running, service.State);
            var profile = Guid.ParseExact(service.Profiles.Issue(nameof(ToolbarMcpTests))[..32], "N");
            await using var client = await AgentBridge.ConnectAsync(service.Endpoint, profile, folder.FullName, deadline.Token);
            Assert.DoesNotContain(await client.ListToolsAsync(cancellationToken: deadline.Token), t => t.Name is "draw_line" or "execute_script");

            async Task<JsonElement> Snapshot(string name, Dictionary<string, object?>? args = null)
            {
                var reply = await client.CallToolAsync(name, args, cancellationToken: deadline.Token);
                Assert.False(reply.IsError);
                return reply.StructuredContent!.Value.GetProperty("data").GetProperty("snapshot");
            }
            async Task<JsonElement[]> Region(int x, int y, int width = 1, int height = 1) =>
                (await Snapshot("read_region", new() { ["x"] = x, ["y"] = y, ["width"] = width, ["height"] = height }))
                    .GetProperty("cells").EnumerateArray().ToArray();
            static int Number(JsonElement value, string field) => value.GetProperty(field).GetInt32();
            static void Empty(JsonElement cell) => Assert.False(cell.GetProperty("active").GetBoolean());
            static void Stone(JsonElement cell)
            {
                Assert.True(cell.GetProperty("active").GetBoolean());
                Assert.Equal(1, Number(cell, "tile"));
            }

            tools.TilePicker.Tile = 1;
            tools.TilePicker.TileStyleActive = true;
            tools.TilePicker.WallStyleActive = false;
            Assert.All(await Region(10, 10, 3), Empty);
            Choose("Pencil");
            Stroke(10, 10, 12, 10);
            var pencil = await Region(10, 10, 3);
            Assert.All(pencil, Stone);

            tools.Brush.Shape = BrushShape.Square;
            tools.Brush.Width = tools.Brush.Height = 3;
            Assert.All(await Region(19, 19, 3, 3), Empty);
            Choose("Brush");
            Stroke(20, 20);
            Assert.All(await Region(19, 19, 3, 3), Stone);
            Empty((await Region(22, 20))[0]);

            Assert.False((await Snapshot("get_selection")).GetProperty("isActive").GetBoolean());
            Choose("Selection");
            Stroke(30, 30, 32, 32);
            var area = await Snapshot("get_selection");
            Assert.True(area.GetProperty("isActive").GetBoolean());
            Assert.Equal((30, 30, 3, 3), (Number(area, "x"), Number(area, "y"), Number(area, "width"), Number(area, "height")));
            tools.TilePicker.TileStyleActive = false;
            tools.TilePicker.WallStyleActive = true;
            tools.TilePicker.Wall = 2;
            Assert.All(await Region(30, 30, 3, 3), cell => Assert.Equal(0, Number(cell, "wall")));
            Choose("Fill");
            Stroke(31, 31);
            var fill = await Region(29, 29, 5, 5);
            for (int i = 0; i < fill.Length; i++)
            {
                bool edge = i % 5 is 0 or 4 || i / 5 is 0 or 4;
                Assert.Equal(edge ? 0 : 2, Number(fill[i], "wall"));
            }
            Choose("Selection");
            Stroke(30, 30, button: MouseButton.Right);
            Assert.False((await Snapshot("get_selection")).GetProperty("isActive").GetBoolean());

            tools.Brush.Width = tools.Brush.Height = 1;
            Choose("Hammer");
            foreach (var (x, shape) in new[] { (40, "SlopeBottomLeft"), (35, "SlopeTopRight") })
            {
                Assert.Equal("Full", (await Region(x, 40))[0].GetProperty("brickStyle").GetString());
                Stroke(x, 40);
                Assert.Equal(shape, (await Region(x, 40))[0].GetProperty("brickStyle").GetString());
            }

            tools.Morph.EnableMoss = false;
            Assert.Equal(203, Number((await Region(45, 45))[0], "tile"));
            Choose("Morph");
            Stroke(45, 45);
            Stone((await Region(45, 45))[0]);

            var info = await Snapshot("get_world_info");
            Assert.Equal((50, 30), (Number(info, "spawnX"), Number(info, "spawnY")));
            Choose("Point");
            Stroke(60, 60);
            info = await Snapshot("get_world_info");
            Assert.Equal((60, 60), (Number(info, "spawnX"), Number(info, "spawnY")));

            var clipboard = new ClipboardBuffer(new(2, 1));
            clipboard.Tiles[0, 0].Wall = 3;
            clipboard.Tiles[1, 0].Wall = 4;
            doc.SelectedSchematic = clipboard;
            doc.CursorTileCoordinate = new(50, 50);
            Assert.All(await Region(50, 50, 2), cell => Assert.Equal(0, Number(cell, "wall")));
            Button PasteAction(string label) => Assert.Single(context.GetVisualDescendants().OfType<PasteStripView>())
                .GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == label);
            Choose("Paste");
            Assert.All(await Region(50, 50, 2), cell => Assert.Equal(0, Number(cell, "wall")));
            Click(PasteAction(Language.common_cancel));
            Assert.Null(doc.Paste);
            Assert.All(await Region(50, 50, 2), cell => Assert.Equal(0, Number(cell, "wall")));
            Choose("Paste");
            Click(PasteAction(Language.common_apply));
            while (doc.Paste != null) await Task.Delay(10, deadline.Token);
            Assert.Equal(new[] { 3, 4 }, (await Region(50, 50, 2)).Select(cell => Number(cell, "wall")));

            Assert.All(await Region(70, 70, 2, 2), Empty);
            Assert.NotEqual(SidebarTab.Sprites, model.Sidebar.Selected);
            Choose("Sprite2");
            Assert.Equal(SidebarTab.Sprites, model.Sidebar.Selected);
            Assert.False(model.Sidebar.IsCollapsed);
            var browser = doc.Inspection.GetSprites(doc);
            browser.SelectedStyle = browser.AllSheets.Single(sheet => sheet.Tile == 21).Styles.First(style => style.Style == 0);
            Stroke(70, 70);
            var chest = await Region(70, 70, 2, 2);
            for (int i = 0; i < chest.Length; i++)
            {
                Assert.True(chest[i].GetProperty("active").GetBoolean());
                Assert.Equal(21, Number(chest[i], "tile"));
                Assert.Equal((18 * (i % 2), 18 * (i / 2)), (Number(chest[i], "frameU"), Number(chest[i], "frameV")));
            }

            // MCP exposes the tile data, but the inspected object and picker are UI state.
            Choose("Arrow");
            var start = surface.TranslatePoint(new Point(65, 65), window)!.Value;
            var end = surface.TranslatePoint(new Point(70, 70), window)!.Value;
            window.MouseDown(start, MouseButton.Right);
            window.MouseMove(end, RawInputModifiers.RightMouseButton);
            Assert.Null(doc.Inspection.SelectedObject);
            window.MouseUp(end, MouseButton.Right);
            Assert.Same(Assert.Single(world.Chests), doc.Inspection.SelectedObject);
            Assert.Equal(SidebarTab.SpecialTiles, model.Sidebar.Selected);
            Assert.Equal(chest.Select(cell => cell.GetRawText()), (await Region(70, 70, 2, 2)).Select(cell => cell.GetRawText()));
            tools.TilePicker.Tile = 2;
            Choose("Picker");
            Stroke(10, 10);
            Assert.Equal(1, tools.TilePicker.Tile);
            var maskSource = (await Region(31, 31))[0];
            Stroke(31, 31, button: MouseButton.Right);
            Assert.Equal(MaskPreset.Custom, tools.MaskSettings.MaskPreset);
            Assert.Equal(MaskMode.Match, tools.MaskSettings.WallMaskMode);
            Assert.Equal(2, tools.MaskSettings.WallMaskValue);
            Assert.Equal(maskSource.GetRawText(), (await Region(31, 31))[0].GetRawText());
            Assert.Equal(pencil.Select(cell => cell.GetRawText()), (await Region(10, 10, 3)).Select(cell => cell.GetRawText()));
            Assert.Equal(WpfTools.Order(), used.Order());
        }
        finally
        {
            window.Close();
            folder.Delete(true);
        }
    }
}
