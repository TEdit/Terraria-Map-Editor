using System;
using System.Collections.Generic;
using System.IO;

namespace TEdit;

// Avalonia can use a partial installation. Keep WPF's Tiles_0 validation unchanged.
public static partial class DependencyChecker
{
    internal static IEnumerable<string> WorkshopRoots()
    {
        foreach (var path in GetSteamLibraryPaths())
            yield return Path.Combine(path, "steamapps", "workshop", "content", "1281930");
    }

    internal static string? FindAvaloniaContent(string? configured)
    {
        static string? Resolve(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            if (Directory.Exists(Path.Combine(path, "Images"))) return path;
            var content = Path.Combine(path, "Content");
            return Directory.Exists(Path.Combine(content, "Images")) ? content : null;
        }

        if (Resolve(configured) is { } selected) return selected;
        if (OperatingSystem.IsWindows())
        {
            if (Resolve(SteamGameInstallLocation()) is { } installed) return installed;
        }
        foreach (var library in GetSteamLibraryPaths())
        {
            var game = Path.Combine(library, "steamapps", "common", "Terraria");
            if (Resolve(game) is { } content) return content;
            if (OperatingSystem.IsMacOS() &&
                Resolve(Path.Combine(game, "Terraria.app", "Contents", "Resources")) is { } mac) return mac;
        }
        return null;
    }
}
