using System;
using System.Linq;
using System.Windows.Media.Imaging;
using TEdit.ViewModel;
using TEdit.Geometry;
using TEdit.Terraria.Objects;
using TEdit.Terraria;
using TEdit.UI;
using Wpf.Ui.Controls;

namespace TEdit.Editor.Tools;

public sealed class PickerTool : BaseTool
{
    public PickerTool(WorldViewModel worldViewModel)
        : base(worldViewModel)
    {
        Icon = new BitmapImage(new Uri(@"pack://application:,,,/TEdit;component/Images/Tools/eyedropper.png"));
        SymbolIcon = SymbolRegular.Eyedropper24;
        ToolType = ToolType.Pixel;
        Name = "Picker";
    }

    public override void MouseDown(TileMouseState e)
    {
        var actions = GetActiveActions(e);
        if (actions.Contains("editor.draw"))
            PickTile(e.Location.X, e.Location.Y);
        else if (actions.Contains("editor.secondary"))
            PickmaskTile(e.Location.X, e.Location.Y);
    }

    public override void MouseMove(TileMouseState e)
    {
        var actions = GetActiveActions(e);
        if (actions.Contains("editor.draw"))
            PickTile(e.Location.X, e.Location.Y);
        else if (actions.Contains("editor.secondary"))
            PickmaskTile(e.Location.X, e.Location.Y);
    }

    private void PickTile(int x, int y)
    {
        var tile = _wvm.CurrentWorld.Tiles[x, y];
        if (!_wvm.TilePicker.SampleTile(tile)) return;
        var sheet = WorldConfiguration.FindSprite(tile.Type);
        if (sheet == null) return;
        var style = sheet.GetStyleFromUV(new Vector2Short(tile.U, tile.V)) ?? sheet.Default;
        if (style == null) return;
        _wvm.SelectedSpriteSheet = sheet;
        _wvm.SelectedSpriteItem = (SpriteItemPreview)style;
    }

    private void PickmaskTile(int x, int y) =>
        _wvm.MaskSettings.SampleMask(_wvm.CurrentWorld.Tiles[x, y]);
}
