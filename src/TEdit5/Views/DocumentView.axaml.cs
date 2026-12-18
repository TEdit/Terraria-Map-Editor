using Avalonia.Controls;
using TEdit5.Services;

namespace TEdit5.Views;

public partial class DocumentView : UserControl
{
    public Control Viewport { get; }

    public DocumentView()
    {
        InitializeComponent();
        Viewport = PlatformHost.Current.CreateWorldViewport();
        ViewportHost.Content = Viewport;
    }
}
