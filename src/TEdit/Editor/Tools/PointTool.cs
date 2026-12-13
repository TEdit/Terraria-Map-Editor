using System;
using System.Linq;
using System.Windows.Media.Imaging;
using TEdit.Terraria;
using TEdit.UI;
using TEdit.ViewModel;
using Wpf.Ui.Controls;

namespace TEdit.Editor.Tools;

public sealed class PointTool : BaseTool
{
    public PointTool(WorldViewModel worldViewModel)
        : base(worldViewModel)
    {
        Icon = new BitmapImage(new Uri(@"pack://application:,,,/TEdit;component/Images/Tools/point.png"));
        SymbolIcon = SymbolRegular.Location24;
        Name = "Point";
        IsActive = false;
        ToolType = ToolType.Npc;
    }

    public override void MouseDown(TileMouseState e)
    {
        var actions = GetActiveActions(e);
        if (actions.Contains("editor.draw") && _wvm.SelectedPoint is { } point)
            _wvm.CurrentWorld.MovePoint(point, e.Location);
    }
}
