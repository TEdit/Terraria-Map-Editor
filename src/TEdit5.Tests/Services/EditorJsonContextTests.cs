using TEdit.Editor.Edits;
using System.Reflection;
using System.Text.Json;
using TEdit.Configuration;
using TEdit.Terraria.Tests.Loaders;
using TEdit.ViewModel;
using TEdit5.Services;
using TEdit5.Services.Plugins;
using TEdit5.ViewModels;

namespace TEdit5.Tests.Services;

public sealed class EditorJsonContextTests
{
    private static readonly JsonSerializerOptions Reflection = JsonMetadataParity.Reflection(new());

    [Test]
    public void GeneratedMetadataMatchesReflection()
    {
        JsonMetadataParity.ShouldMatchReflection(EditorJsonContext.Default, typeof(EditorPreferences), typeof(LayerSettings),
            typeof(Dictionary<string, WorldViewState>), typeof(Dictionary<string, bool>)).ShouldBeGreaterThan(100);
        JsonMetadataParity.ShouldMatchReflection(HouseLayoutJsonContext.Default, typeof(HouseLayout)).ShouldBeGreaterThan(5);
    }

    [Test]
    public void EveryLayerSettingIsStored()
    {
        // ReactiveUI generates these members, and the JSON generator cannot see all the forms that it supports.
        var expected = typeof(LayerSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Select(p => p.Name).Where(name => name != nameof(LayerSettings.ShowAllWires));
        EditorJsonContext.Default.LayerSettings.Properties.Where(p => p.Get != null && p.Set != null).Select(p => p.Name)
            .ShouldBe(expected, ignoreOrder: true);
    }

    [Test]
    public void ChangedPreferencesReadAndWriteTheSameAsWithReflection()
    {
        var layers = new LayerSettings();
        foreach (var property in typeof(LayerSettings).GetProperties().Where(p => p.CanWrite && p.Name != nameof(LayerSettings.ShowAllWires)))
            property.SetValue(layers, property.GetValue(layers) switch
            {
                bool value => !value,
                int value => value + 3,
                float value => value + .1f,
                PixelMapColorMode value => Enum.GetValues<PixelMapColorMode>().First(mode => mode != value),
                FilterManager.FilterMode => FilterManager.FilterMode.Hide,
                var value => throw new NotSupportedException($"{property.Name}: {value}")
            });
        var preferences = new EditorPreferences
        {
            Language = "ja-JP", RecentWorlds = ["C:\\Worlds\\é <a> & 'b'.wld"], AllowErrorReports = false, MaxBackups = 4,
            MainWindowBounds = new(-5, 10, 800, 600, true), Layers = layers, Hidden = [SidebarTab.Bestiary],
            PanelOrder = [SidebarTab.Find, SidebarTab.Palette], PanelWidth = 333.3, Shortcuts = new() { ["copy"] = ["Ctrl+C", "Ctrl+Insert"] },
            PaintTools = new() { Paint = new() { Tile = 5, TileMask = new(TEdit.Editor.MaskMode.Match, 2) }, PencilRouting = new(true, default, null) },
            InstantPaste = true
        };

        var json = JsonSerializer.Serialize(preferences, EditorJsonContext.Default.EditorPreferences);

        json.ShouldBe(JsonSerializer.Serialize(preferences, Reflection));
        var copy = JsonSerializer.Deserialize(json, EditorJsonContext.Default.EditorPreferences)!;
        JsonSerializer.Serialize(copy, Reflection).ShouldBe(json);
        JsonSerializer.Serialize(copy.Layers, Reflection).ShouldNotBe(JsonSerializer.Serialize(new LayerSettings(), Reflection));
    }

    [Test]
    public void MembersMissingFromOlderFilesKeepTheirDefaults()
    {
        var preferences = JsonSerializer.Deserialize("""{"Layers":{"ShowGrid":false},"PaintTools":{"Paint":{"Tile":5}}}""",
            EditorJsonContext.Default.EditorPreferences)!;
        preferences.PanelWidth.ShouldBe(440);
        preferences.Layers.ShowGrid.ShouldBeFalse();
        preferences.Layers.ShowTiles.ShouldBeTrue();
        preferences.PaintTools!.Paint.ShouldBe(new PaintModePreferences { Tile = 5 });

        var layout = JsonSerializer.Deserialize("""{"count":"2","ROOMS":[{"name":"a","x":1,},],/* none */}""",
            HouseLayoutJsonContext.Default.HouseLayout)!;
        layout.Count.ShouldBe(2);
        layout.Rooms.ShouldBe([new HousePart("a", 1, 0, 0, 0)]);
        layout.Roofs.ShouldBeEmpty();
    }
}
