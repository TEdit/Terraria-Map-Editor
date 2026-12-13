using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace TEdit5.Views;

internal static class EditorIcons
{
    public static Geometry Get(string key) =>
        Application.Current!.TryGetResource(key, null, out var value) && value is Geometry geometry
            ? geometry : throw new InvalidOperationException(key);

    public static PathIcon Create(string key, double size) =>
        new() { Data = Get(key), Width = size, Height = size };
}
