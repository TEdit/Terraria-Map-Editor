using System;
using System.Windows.Media.Imaging;
using TEdit.Terraria;
using TEdit.ViewModel;
using TEdit.Geometry;
using TEdit.Render;
using TEdit.UI;
using Wpf.Ui.Controls;

namespace TEdit.Editor.Tools;

public sealed class FillTool : BaseTool
{
    public FillTool(WorldViewModel worldViewModel)
        : base(worldViewModel)
    {
        Icon = new BitmapImage(new Uri(@"pack://application:,,,/TEdit;component/Images/Tools/paintcan.png"));
        SymbolIcon = SymbolRegular.PaintBucket24;
        Name = "Fill";
        ToolType = ToolType.Pixel;
    }

    public override void MouseDown(TileMouseState e)
    {
        if (_wvm.UndoManager == null) return;

        var actions = GetActiveActions(e);
        if (actions.Contains("editor.draw") &&
            (_wvm.TilePicker.PaintMode == PaintMode.TileAndWall ||
             _wvm.TilePicker.PaintMode == PaintMode.Liquid))
        {
            Flood(e.Location);
            _wvm.UndoManager.SaveUndo(Title);
        }
    }

    public void Flood(Vector2Int32 pt)
    {
        using var operation = _wvm.BeginWorldOperation(nameof(Flood));
        if (operation == null) return;
        _wvm.WorldEditor.FloodFill(pt, (left, y, height, width) =>
        {
            for (int x = left; x < left + width; x++)
                _wvm.UpdateRenderPixel(x, y);
            BlendRules.ResetUVCache(_wvm, left, y, width, height);
        });
    }
}
