using System.Linq;
using System.Windows;
using TEdit.Terraria;
using TEdit.Geometry;
using TEdit.ViewModel;

namespace TEdit.Editor.Plugins;

public class RemoveAllChestsPlugin : BasePlugin
{
    public RemoveAllChestsPlugin(WorldViewModel worldViewModel)
        : base(worldViewModel)
    {
        Name = "Remove All Chests";
        TitleKey = "plugin_removeallchests_menu";
    }

    protected override async System.Threading.Tasks.Task ExecuteCoreAsync()
    {
        if (_wvm.CurrentWorld == null) return;

        if (!await App.DialogService.ShowConfirmationAsync(
                Properties.Language.dialog_delete_chests_title,
                Properties.Language.dialog_delete_all_chests_prompt))
            return;

        var chestLocations = _wvm.CurrentWorld.Chests.Select(chest => new Vector2Int32 { X = chest.X, Y = chest.Y }).ToList();

        foreach (var location in chestLocations)
        {
            for (int x = location.X; x < location.X + 2; x++)
            {
                for (int y = location.Y; y < location.Y + 2; y++)
                {

                    if (_wvm.CurrentWorld.ValidTileLocation(x, y) && _wvm.CurrentWorld.Tiles[x, y].Type == (int)TileType.Chest)
                    {
                        _wvm.UndoManager.SaveTile(x, y);
                        _wvm.CurrentWorld.Tiles[x, y].ClearTile();
                        _wvm.UpdateRenderPixel(x, y);
                    }
                }
            }
        }

        _wvm.UndoManager.SaveUndo(Title);

    }
}
