using Avalonia.Controls;
using TEdit5.Controls;
using TEdit5.Services;

namespace TEdit5.Views;

public partial class DocumentView : UserControl
{
    public Control Viewport { get; }

    public DocumentView()
    {
        InitializeComponent();
        Viewport = PlatformHost.Current.CreateWorldViewport();
#if !TEDIT_ANDROID
        if (Viewport is DesktopGlWorldRenderBox world)
        {
            world.Outline = new SelectionOutline();
            world.Handles = new ShapeHandles();
            ViewportHost.Content = new Grid { Children = { world, world.Outline, world.Handles } };
            return;
        }
#endif
        ViewportHost.Content = Viewport;
    }
}
