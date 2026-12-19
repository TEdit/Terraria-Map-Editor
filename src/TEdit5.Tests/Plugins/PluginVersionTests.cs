using TEdit.Editor.Edits;
using TEdit.Terraria;
using TEdit5.Editor;
using TEdit5.Services;
using TEdit5.Services.Plugins;
using TEdit5.ViewModels;

namespace TEdit5.Tests.Plugins;

// The picker setting is global, so keep these cases isolated from other version tests.
[NotInParallel]
public sealed class PluginVersionTests
{
    private static MainWindowViewModel Create(uint version)
    {
        var tools = new ToolSelectionViewModel([new ArrowTool()]);
        var shell = new MainWindowViewModel(new DocumentService(), tools);
        var world = new World(20, 20, nameof(PluginVersionTests)) { Version = version, Tiles = new Tile[20, 20] };
        shell.ReplaceDocument(new DocumentViewModel(world, tools, tools.TilePicker));
        return shell;
    }

    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments("Latest")]
    [Arguments("1.2.4.1")]
    public async Task RemoveWoodenCrateClearsAllFourCellsAndRestoresThemOnUndo(string version)
    {
        using var shell = Create(WorldConfiguration.CompatibleVersion);
        var doc = shell.SelectedDocument!;
        shell.SpecificContentVersion = version;
        var tiles = doc.World.Tiles;
        for (int x = 0; x < 2; x++)
        for (int y = 0; y < 2; y++)
            tiles[x + 1, y + 1] = new Tile { IsActive = true, Type = 376, U = (short)(18 * x), V = (short)(18 * y) };

        await Assert.That(await TerrainTools.RemoveAsync(doc.Session, "Wooden Crate", "")).IsEqualTo(1);
        await Assert.That(tiles.Cast<Tile>()).DoesNotContain(tile => tile.IsActive);
        doc.NavigateHistory(0);
        await Assert.That(tiles.Cast<Tile>().Count(t => t.IsActive && t.Type == 376)).IsEqualTo(4);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments(38)]
    [Arguments(102)]
    public async Task StatueGeneratorUsesCompleteCatalogWhenLocked(int version)
    {
        using var shell = Create((uint)version);
        shell.LockToWorldVersion = true;
        var buffer = StatueGenerator.Generate("A", 1, 0, 64, StatueAlignment.Left);
        await Assert.That(buffer.Tiles.Cast<Tile>()).Contains(tile => tile.IsActive && tile.Type == 337);
        await Assert.That(shell.LockToWorldVersion).IsTrue();
        await Assert.That(shell.SelectedDocument!.IsModified).IsFalse();
    }
}
