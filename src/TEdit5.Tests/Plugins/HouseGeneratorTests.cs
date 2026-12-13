using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using TEdit.Editor.Clipboard;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit5.Services.Plugins;
using TEdit5.ViewModels;
using TEdit5.Views.Plugins;

namespace TEdit5.Tests.Plugins;

public sealed class HouseGeneratorTests
{
    private static HouseTemplate Template()
    {
        var source = new ClipboardBuffer(new(4, 4));
        for (int x = 0; x < 4; x++)
            for (int y = 0; y < 4; y++)
                source.Tiles[x, y] = new Tile { Type = 1, IsActive = true, TileColor = (byte)(y + 1) };
        return new("home", source, new HouseLayout
        {
            Count = 2, Rooms = [new("Kitchen", 0, 1, 2, 1), new("Bedroom", 2, 1, 2, 1)],
            Roofs = [new("West", 0, 0, 2, 1), new("East", 2, 0, 2, 1)]
        });
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task RoomVariantsStayIndependentWhileRoofsCanBeLinked()
    {
        var template = Template();
        var build = template.GenerateVariants(new Random(1));
        await Assert.That(build.SyncRoofs).IsTrue();
        await Assert.That(build[3]).IsEqualTo(build[2]);
        build[0] = 0;
        build[1] = 1;
        build[3] = 0;
        var previous = build.Render();
        await Assert.That(build[2]).IsEqualTo(0);
        build.Synchronize(false);
        build[2] = 1;
        var split = build.Render();
        await Assert.That(split.Tiles[0, 0].TileColor).IsEqualTo(3);
        await Assert.That(split.Tiles[3, 0].TileColor).IsEqualTo(1);
        await Assert.That(split.Tiles[0, 1].TileColor).IsEqualTo(2);
        await Assert.That(split.Tiles[3, 1].TileColor).IsEqualTo(4);
        build.Synchronize(true);
        await Assert.That(build[3]).IsEqualTo(1);
        await Assert.That(previous.Tiles[0, 0].TileColor).IsEqualTo(1);
        await Assert.That(template.Source.Tiles[0, 0].TileColor).IsEqualTo(1);
        await Assert.That(() => build[0] = 2).ThrowsExactly<ArgumentOutOfRangeException>();
        await Assert.That(() => build[1] = -1).ThrowsExactly<ArgumentOutOfRangeException>();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments(360, 380)]
    [Arguments(820, 560)]
    public async Task ImportEditExportAndRemovePreserveSourceAndClipboard(int width, int height)
    {
        var folder = Directory.CreateTempSubdirectory();
        var owner = new Window();
        var world = new World(90, 120, "test") { Tiles = new Tile[120, 90], Version = WorldConfiguration.CompatibleVersion };
        var tools = new ToolSelectionViewModel([]);
        using var doc = new DocumentViewModel(world, tools, tools.TilePicker);
        var window = new HouseGeneratorWindow(() => doc) { Width = width, Height = height };
        Button Action(string text) => window.GetVisualDescendants().OfType<Button>()
            .Single(b => b.Content is TextBlock label && label.Text == text);
        void Click(string text) => Action(text).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        NumericUpDown Field(string name) => window.GetVisualDescendants().OfType<NumericUpDown>()
            .Single(n => AutomationProperties.GetName(n) == name);
        try
        {
            var template = Template();
            var source = Path.Combine(folder.FullName, "home.TEditHGSch");
            var layout = Path.ChangeExtension(source, ".json");
            template.Source.Save(source, world.Version);
            File.WriteAllText(layout, JsonSerializer.Serialize(template.Layout));
            var sourceData = File.ReadAllBytes(source);
            var layoutData = File.ReadAllBytes(layout);
            owner.Show();
            window.Show(owner);
            await window.ImportAsync(source);
            Click(Language.common_generate);
            window.UpdateLayout();
            await Assert.That(window.Result).IsNotNull();
            await Assert.That(window.GetVisualDescendants().OfType<ListBox>().Single().Items).HasSingleItem();
            var sync = window.GetVisualDescendants().OfType<CheckBox>().Single();
            await Assert.That(sync.IsChecked).IsTrue();
            Field("West").Value = 1;
            await Assert.That(Field("East").Value).IsEqualTo(1m);
            sync.IsChecked = false;
            var east = window.GetVisualDescendants().OfType<Slider>().Single(s => AutomationProperties.GetName(s) == "East");
            east.Value = 0;
            await Assert.That(Field("East").Value).IsEqualTo(0m);
            await Assert.That(Field("West").Value).IsEqualTo(1m);
            Field("Kitchen").Value = 0;
            Click(Language.menu_edit_copy);
            await Assert.That(doc.Schematics.ShouldHaveSingleItem().Tiles[3, 0].TileColor).IsEqualTo(1);
            sync.IsChecked = true;
            await Assert.That(window.Result!.Tiles[3, 0].TileColor).IsEqualTo(3);
            await Assert.That(doc.Schematics[0].Tiles[3, 0].TileColor).IsEqualTo(1);
            foreach (var control in new Control[] { Action(Language.common_generate), Action(Language.menu_edit_copy),
                         Action(Language.common_save), Action(Language.menu_file_saveas), Field("Kitchen"), east })
            {
                var point = control.TranslatePoint(default, window)!.Value;
                await Assert.That(point.X).IsBetween(0, window.ClientSize.Width);
                await Assert.That(point.X + control.Bounds.Width).IsBetween(0, window.ClientSize.Width + 1);
            }
            if (width < 600)
                await Assert.That(window.GetVisualDescendants().OfType<ScrollViewer>()).Contains(scroll => scroll.Content is StackPanel && scroll.Extent.Height > scroll.Viewport.Height);

            await Assert.That(await window.ExportAsync(source)).IsTrue();
            var output = source + ".TEditSch";
            await Assert.That(ClipboardBuffer.Load(output).Tiles[3, 0].TileColor).IsEqualTo(3);
            Field("West").Value = 0;
            var declined = window.ExportAsync(output);
            window.OwnedWindows.ShouldHaveSingleItem().Close(1);
            await Assert.That(await declined).IsFalse();
            await Assert.That(ClipboardBuffer.Load(output).Tiles[3, 0].TileColor).IsEqualTo(3);
            var approved = window.ExportAsync(output);
            window.OwnedWindows.ShouldHaveSingleItem().Close(0);
            await Assert.That(await approved).IsTrue();
            await Assert.That(ClipboardBuffer.Load(output).Tiles[3, 0].TileColor).IsEqualTo(1);
            Click(Language.common_clear);
            await Assert.That(window.Result).IsNull();
            await Assert.That(Action(Language.common_save).IsEnabled).IsFalse();
            await Assert.That(Action(Language.common_generate).IsEnabled).IsTrue();
            Click(Language.common_generate);
            Click(Language.common_remove);
            await Assert.That(window.Result).IsNull();
            await Assert.That(Action(Language.common_generate).IsEnabled).IsFalse();
            await Assert.That(File.ReadAllBytes(source).AsSpan().SequenceEqual(sourceData)).IsTrue();
            await Assert.That(File.ReadAllBytes(layout).AsSpan().SequenceEqual(layoutData)).IsTrue();
            await Assert.That(doc.Schematics).HasSingleItem();
            await Assert.That(doc.IsModified).IsFalse();
        }
        finally { owner.Close(); folder.Delete(true); }
    }
}
