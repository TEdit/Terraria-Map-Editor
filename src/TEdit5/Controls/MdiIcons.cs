using System;
using System.Collections.Generic;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace TEdit5.Controls;

/// <summary>
/// Native replacement for the Projektanker "mdi-*" icons used by the tool bar.
/// Path data is from Pictogrammers Material Design Icons
/// (https://github.com/Templarian/MaterialDesign-SVG, svg/*.svg at 9e04201d4557),
/// See THIRD-PARTY-NOTICES.txt for licensing. Each path uses the icons' 24x24 design box.
/// </summary>
public static class MdiIcons
{
    private static readonly Dictionary<string, string> PathData = new(StringComparer.Ordinal)
    {
        ["mdi-brush"] = "M20.71,4.63L19.37,3.29C19,2.9 18.35,2.9 17.96,3.29L9,12.25L11.75,15L20.71,6.04C21.1,5.65 21.1,5 20.71,4.63M7,14A3,3 0 0,0 4,17C4,18.31 2.84,19 2,19C2.92,20.22 4.5,21 6,21A4,4 0 0,0 10,17A3,3 0 0,0 7,14Z",
        ["mdi-cursor-default"] = "M13.64,21.97C13.14,22.21 12.54,22 12.31,21.5L10.13,16.76L7.62,18.78C7.45,18.92 7.24,19 7,19A1,1 0 0,1 6,18V3A1,1 0 0,1 7,2C7.24,2 7.47,2.09 7.64,2.23L7.65,2.22L19.14,11.86C19.57,12.22 19.62,12.85 19.27,13.27C19.12,13.45 18.91,13.57 18.7,13.61L15.54,14.23L17.74,18.96C18,19.46 17.76,20.05 17.26,20.28L13.64,21.97Z",
        ["mdi-select"] = "M4,3H5V5H3V4A1,1 0 0,1 4,3M20,3A1,1 0 0,1 21,4V5H19V3H20M15,5V3H17V5H15M11,5V3H13V5H11M7,5V3H9V5H7M21,20A1,1 0 0,1 20,21H19V19H21V20M15,21V19H17V21H15M11,21V19H13V21H11M7,21V19H9V21H7M4,21A1,1 0 0,1 3,20V19H5V21H4M3,15H5V17H3V15M21,15V17H19V15H21M3,11H5V13H3V11M21,11V13H19V11H21M3,7H5V9H3V7M21,7V9H19V7H21Z",
        ["mdi-pencil"] = "M20.71,7.04C21.1,6.65 21.1,6 20.71,5.63L18.37,3.29C18,2.9 17.35,2.9 16.96,3.29L15.12,5.12L18.87,8.87M3,17.25V21H6.75L17.81,9.93L14.06,6.18L3,17.25Z",
    };

    private static readonly Dictionary<string, Geometry> Cache = new(StringComparer.Ordinal);

    /// <summary>Converts an "mdi-*" icon name to its geometry; unknown names yield no geometry.</summary>
    public static readonly FuncValueConverter<string?, Geometry?> FromName = new(name =>
    {
        if (name is null || !PathData.TryGetValue(name, out var data)) return null;
        if (!Cache.TryGetValue(name, out var geometry))
        {
            geometry = StreamGeometry.Parse(data);
            Cache[name] = geometry;
        }
        return geometry;
    });
}
