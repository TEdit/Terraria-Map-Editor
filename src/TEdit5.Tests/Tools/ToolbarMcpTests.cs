using TUnit.Assertions.Enums;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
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
        ["Paste", "Arrow", "Selection", "Picker", "Pencil", "Brush", "Shape", "Hammer", "Fill", "Point", "Sprite2", "Morph"];

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task RegisteredToolbarEditsAreVisibleToAnInspectOnlyClient()
    {
        var app = Application.Current.ShouldBeOfType<App>();
        await Assert.That(app.Services.GetRequiredService<EditorPreferences>().Persist).IsFalse();
        var tools = app.Services.GetRequiredService<ToolSelectionViewModel>();
        await Assert.That(tools.Slots.Select(slot => slot.Name)).IsEquivalentTo(WpfTools, CollectionOrdering.Matching);
        await Assert.That(tools.Tools.Select(tool => tool.Name).Order()).IsEquivalentTo(WpfTools.Order(), CollectionOrdering.Matching);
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
            await Assert.That(buttons.Select(b => b.CommandParameter.ShouldBeAssignableTo<IMouseTool>()!.Name)).IsEquivalentTo(WpfTools, CollectionOrdering.Matching);
            foreach (var b in buttons)
            {
                (b.IsEffectivelyEnabled && b.IsEffectivelyVisible).ShouldBeTrue();
                b.GetVisualDescendants().OfType<PathIcon>().First().Data.ShouldNotBeNull();
                string.IsNullOrWhiteSpace(AutomationProperties.GetName(b)).ShouldBeFalse();
            }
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
                if (name == "Paste") doc.Paste.ShouldNotBeNull();
                else
                {
                    tools.ActiveTool.ShouldBeSameAs(button.CommandParameter);
                    button.Classes.ShouldContain("active");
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

            await using var service = new McpServerService(new McpEditor(model), folder.FullName);
            using var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            await service.ApplyAsync(new(true, port, AllowEdits: false));
            await Assert.That(service.State).IsEqualTo(HostState.Running);
            var profile = Guid.ParseExact(service.Profiles.Issue(nameof(ToolbarMcpTests))[..32], "N");
            await using var client = await AgentBridge.ConnectAsync(service.Endpoint, profile, folder.FullName, deadline.Token);
            await Assert.That(await client.ListToolsAsync(cancellationToken: deadline.Token)).DoesNotContain(t => t.Name is "draw_line" or "execute_script");

            async Task<JsonElement> Snapshot(string name, Dictionary<string, object?>? args = null)
            {
                var reply = await client.CallToolAsync(name, args, cancellationToken: deadline.Token);
                await Assert.That(reply.IsError).IsFalse();
                return reply.StructuredContent!.Value.GetProperty("data").GetProperty("snapshot");
            }
            async Task<JsonElement[]> Region(int x, int y, int width = 1, int height = 1) =>
                (await Snapshot("read_region", new() { ["x"] = x, ["y"] = y, ["width"] = width, ["height"] = height }))
                    .GetProperty("cells").EnumerateArray().ToArray();
            static int Number(JsonElement value, string field) => value.GetProperty(field).GetInt32();
            static void Empty(JsonElement cell) => cell.GetProperty("active").GetBoolean().ShouldBeFalse();
            static void Stone(JsonElement cell)
            {
                cell.GetProperty("active").GetBoolean().ShouldBeTrue();
                Number(cell, "tile").ShouldBe(1);
            }

            tools.TilePicker.Tile = 1;
            tools.TilePicker.TileStyleActive = true;
            tools.TilePicker.WallStyleActive = false;
            foreach (var item in await Region(10, 10, 3)) Empty(item);
            Choose("Pencil");
            Stroke(10, 10, 12, 10);
            var pencil = await Region(10, 10, 3);
            foreach (var item in pencil) Stone(item);

            tools.Brush.Shape = BrushShape.Square;
            tools.Brush.Width = tools.Brush.Height = 3;
            foreach (var item in await Region(19, 19, 3, 3)) Empty(item);
            Choose("Brush");
            Stroke(20, 20);
            foreach (var item in await Region(19, 19, 3, 3)) Stone(item);
            Empty((await Region(22, 20))[0]);
            Choose("Shape");
            Stroke(65, 12, 72, 19);
            Empty((await Region(65, 12))[0]);
            tools.Drawing.Apply(doc);
            Stone((await Region(65, 12))[0]);
            Empty((await Region(68, 15))[0]);

            await Assert.That((await Snapshot("get_selection")).GetProperty("isActive").GetBoolean()).IsFalse();
            Choose("Selection");
            Stroke(30, 30, 32, 32);
            var area = await Snapshot("get_selection");
            await Assert.That(area.GetProperty("isActive").GetBoolean()).IsTrue();
            await Assert.That((Number(area, "x"), Number(area, "y"), Number(area, "width"), Number(area, "height"))).IsEqualTo((30, 30, 3, 3));
            tools.TilePicker.TileStyleActive = false;
            tools.TilePicker.WallStyleActive = true;
            tools.TilePicker.Wall = 2;
            foreach (var cell in await Region(30, 30, 3, 3)) Number(cell, "wall").ShouldBe(0);
            Choose("Fill");
            Stroke(31, 31);
            var fill = await Region(29, 29, 5, 5);
            for (int i = 0; i < fill.Length; i++)
            {
                bool edge = i % 5 is 0 or 4 || i / 5 is 0 or 4;
                await Assert.That(Number(fill[i], "wall")).IsEqualTo(edge ? 0 : 2);
            }
            Choose("Selection");
            Stroke(30, 30, button: MouseButton.Right);
            await Assert.That((await Snapshot("get_selection")).GetProperty("isActive").GetBoolean()).IsFalse();

            tools.Brush.Width = tools.Brush.Height = 1;
            Choose("Hammer");
            foreach (var (x, shape) in new[] { (40, "SlopeBottomLeft"), (35, "SlopeTopRight") })
            {
                await Assert.That((await Region(x, 40))[0].GetProperty("brickStyle").GetString()).IsEqualTo("Full");
                Stroke(x, 40);
                await Assert.That((await Region(x, 40))[0].GetProperty("brickStyle").GetString()).IsEqualTo(shape);
            }

            tools.Morph.EnableMoss = false;
            await Assert.That(Number((await Region(45, 45))[0], "tile")).IsEqualTo(203);
            Choose("Morph");
            Stroke(45, 45);
            Stone((await Region(45, 45))[0]);

            var info = await Snapshot("get_world_info");
            await Assert.That((Number(info, "spawnX"), Number(info, "spawnY"))).IsEqualTo((50, 30));
            Choose("Point");
            Stroke(60, 60);
            info = await Snapshot("get_world_info");
            await Assert.That((Number(info, "spawnX"), Number(info, "spawnY"))).IsEqualTo((60, 60));

            var clipboard = new ClipboardBuffer(new(2, 1));
            clipboard.Tiles[0, 0].Wall = 3;
            clipboard.Tiles[1, 0].Wall = 4;
            doc.SelectedSchematic = clipboard;
            doc.CursorTileCoordinate = new(50, 50);
            foreach (var cell in await Region(50, 50, 2)) Number(cell, "wall").ShouldBe(0);
            Button PasteAction(string label) => context.GetVisualDescendants().OfType<PasteStripView>().ShouldHaveSingleItem()
                .GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == label);
            Choose("Paste");
            foreach (var cell in await Region(50, 50, 2)) Number(cell, "wall").ShouldBe(0);
            Click(PasteAction(Language.common_cancel));
            await Assert.That(doc.Paste).IsNull();
            foreach (var cell in await Region(50, 50, 2)) Number(cell, "wall").ShouldBe(0);
            Choose("Paste");
            Click(PasteAction(Language.common_apply));
            while (doc.Paste != null) await Task.Delay(10, deadline.Token);
            await Assert.That((await Region(50, 50, 2)).Select(cell => Number(cell, "wall"))).IsEquivalentTo(new[] { 3, 4 }, CollectionOrdering.Matching);

            foreach (var item in await Region(70, 70, 2, 2)) Empty(item);
            await Assert.That(model.Sidebar.Selected).IsNotEqualTo(SidebarTab.Sprites);
            Choose("Sprite2");
            await Assert.That(model.Sidebar.Selected).IsEqualTo(SidebarTab.Sprites);
            await Assert.That(model.Sidebar.IsCollapsed).IsFalse();
            var browser = doc.Inspection.GetSprites(doc);
            browser.SelectedStyle = browser.AllSheets.Single(sheet => sheet.Tile == 21).Styles.First(style => style.Style == 0);
            Stroke(70, 70);
            var chest = await Region(70, 70, 2, 2);
            for (int i = 0; i < chest.Length; i++)
            {
                await Assert.That(chest[i].GetProperty("active").GetBoolean()).IsTrue();
                await Assert.That(Number(chest[i], "tile")).IsEqualTo(21);
                await Assert.That((Number(chest[i], "frameU"), Number(chest[i], "frameV"))).IsEqualTo((18 * (i % 2), 18 * (i / 2)));
            }

            // MCP exposes the tile data, but the inspected object and picker are UI state.
            Choose("Arrow");
            var start = surface.TranslatePoint(new Point(65, 65), window)!.Value;
            var end = surface.TranslatePoint(new Point(70, 70), window)!.Value;
            window.MouseDown(start, MouseButton.Right);
            window.MouseMove(end, RawInputModifiers.RightMouseButton);
            await Assert.That(doc.Inspection.SelectedObject).IsNull();
            window.MouseUp(end, MouseButton.Right);
            await Assert.That(doc.Inspection.SelectedObject).IsSameReferenceAs(world.Chests.ShouldHaveSingleItem());
            await Assert.That(model.Sidebar.Selected).IsEqualTo(SidebarTab.SpecialTiles);
            await Assert.That((await Region(70, 70, 2, 2)).Select(cell => cell.GetRawText())).IsEquivalentTo(chest.Select(cell => cell.GetRawText()), CollectionOrdering.Matching);
            tools.TilePicker.Tile = 2;
            Choose("Picker");
            Stroke(10, 10);
            await Assert.That(tools.TilePicker.Tile).IsEqualTo(1);
            var maskSource = (await Region(31, 31))[0];
            Stroke(31, 31, button: MouseButton.Right);
            await Assert.That(tools.MaskSettings.MaskPreset).IsEqualTo(MaskPreset.Custom);
            await Assert.That(tools.MaskSettings.WallMaskMode).IsEqualTo(MaskMode.Match);
            await Assert.That(tools.MaskSettings.WallMaskValue).IsEqualTo(2);
            await Assert.That((await Region(31, 31))[0].GetRawText()).IsEqualTo(maskSource.GetRawText());
            await Assert.That((await Region(10, 10, 3)).Select(cell => cell.GetRawText())).IsEquivalentTo(pencil.Select(cell => cell.GetRawText()), CollectionOrdering.Matching);
            await Assert.That(used.Order()).IsEquivalentTo(WpfTools.Order(), CollectionOrdering.Matching);
        }
        finally
        {
            window.Close();
            folder.Delete(true);
        }
    }
}
