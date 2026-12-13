using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TEdit5.Services;

namespace TEdit.Configuration;

internal static class TexturePaths
{
    public static string? ContentDirectory(string? configured = null) =>
        DependencyChecker.FindAvaloniaContent(Environment.GetEnvironmentVariable("TEDIT_TERRARIA_CONTENT") ?? configured);

    public static string CacheDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TEdit5", "Textures");

    public static IEnumerable<string> ModRoots(EditorPreferences preferences)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string?[] configured = [preferences.ModFolder, preferences.SteamWorkshopPath];
        string[] local =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "Terraria", "tModLoader", "Mods"),
            Path.Combine(home, "Documents", "My Games", "Terraria", "tModLoader", "Mods"),
            Path.Combine(home, ".local", "share", "Terraria", "tModLoader", "Mods"),
            Path.Combine(home, "Library", "Application Support", "Terraria", "tModLoader", "Mods")
        ];
        return configured.OfType<string>().Concat(local).Concat(DependencyChecker.WorkshopRoots())
            .Where(Directory.Exists).Select(Path.GetFullPath)
            .Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    }
}
