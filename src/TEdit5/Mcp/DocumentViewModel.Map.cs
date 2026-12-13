using System;
using System.Threading;
using System.Threading.Tasks;
using TEdit.Geometry;

namespace TEdit5.ViewModels;

public partial class DocumentViewModel
{
    internal Func<object>? GetMapView { get; set; }
    internal Action<int, int, float>? SetMapView { get; set; }
    internal Func<RectangleInt32, int, CancellationToken, Task<byte[]?>>? CaptureMapRegionAsync { get; set; }
}
