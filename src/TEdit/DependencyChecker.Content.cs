using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Microsoft.Win32;

namespace TEdit;

public static partial class DependencyChecker
{
    // Registry access is optional in sandboxed installations. A denied lookup
    // should behave like a missing key so the filesystem search still runs.
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static string? ReadSteamRegistryPath(RegistryHive hive, string path, string name)
    {
        try
        {
            var root = hive == RegistryHive.CurrentUser ? Registry.CurrentUser : Registry.LocalMachine;
            using var key = root.OpenSubKey(path);
            return key?.GetValue(name) as string;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static string? SteamGameInstallLocation() => ReadSteamRegistryPath(RegistryHive.LocalMachine,
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam App 105600", "InstallLocation");

    /// <summary>
    /// Enumerates all Steam user IDs that have Terraria cloud world files.
    /// Returns (steamUserId, worldsFolderPath) pairs.
    /// </summary>
    public static List<(string UserId, string WorldsPath)> GetAllSteamCloudWorldPaths()
    {
        var results = new List<(string, string)>();
        string? steamPath = GetSteamPath();
        if (string.IsNullOrEmpty(steamPath)) return results;

        string userDataPath = Path.Combine(steamPath, "userdata");
        if (!Directory.Exists(userDataPath)) return results;

        foreach (var userDir in Directory.GetDirectories(userDataPath))
        {
            string userId = Path.GetFileName(userDir);
            // Skip non-numeric folders (e.g. "anonymous")
            if (!int.TryParse(userId, out _)) continue;

            string worldsDir = Path.Combine(userDir, "105600", "remote", "worlds");
            if (Directory.Exists(worldsDir) &&
                Directory.GetFiles(worldsDir, "*.wld").Length > 0)
            {
                results.Add((userId, worldsDir));
            }
        }

        return results;
    }

    public static string? FindContentDirectory(string? configured = null)
    {
        static string? Resolve(string? root)
        {
            if (string.IsNullOrWhiteSpace(root)) return null;
            if (File.Exists(Path.Combine(root, "Images", "Tiles_0.xnb"))) return root;
            string content = Path.Combine(root, "Content");
            return File.Exists(Path.Combine(content, "Images", "Tiles_0.xnb")) ? content : null;
        }

        if (Resolve(configured) is { } explicitPath) return explicitPath;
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

    /// <summary>
    /// Returns the Steam installation path from the registry, or null if not found.
    /// </summary>
    public static string? GetSteamPath()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsMacOS()) return Path.Combine(home, "Library", "Application Support", "Steam");
        if (!OperatingSystem.IsWindows())
        {
            return new[] { ".local/share/Steam", ".steam/steam", ".var/app/com.valvesoftware.Steam/.local/share/Steam" }
                .Select(folder => Path.Combine(home, folder)).FirstOrDefault(Directory.Exists);
        }

        var steamPath = ReadSteamRegistryPath(RegistryHive.CurrentUser, @"Software\Valve\Steam", "SteamPath");
        if (!string.IsNullOrEmpty(steamPath)) return steamPath.Replace("/", "\\");

        // Fallback: Program Files (x86)\Steam
        string fallback = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
        return Directory.Exists(fallback) ? fallback : null;
    }

    /// <summary>
    /// Reads Steam's libraryfolders.vdf to find all Steam library paths.
    /// Falls back to registry SteamPath if vdf is not found.
    /// </summary>
    private static List<string> GetSteamLibraryPaths()
    {
        var paths = new List<string>();

        var steamPath = GetSteamPath();
        if (string.IsNullOrEmpty(steamPath))
            return paths;

        paths.Add(steamPath);

        // Parse libraryfolders.vdf for additional library locations
        string vdfPath = Path.Combine(steamPath, "steamapps", "libraryfolders.vdf");
        if (File.Exists(vdfPath))
        {
            try
            {
                string content = File.ReadAllText(vdfPath);
                // Match "path" entries: "path"		"C:\\SteamLibrary"
                foreach (System.Text.RegularExpressions.Match match in
                    System.Text.RegularExpressions.Regex.Matches(content, "\"path\"\\s+\"([^\"]+)\""))
                {
                    string libPath = match.Groups[1].Value.Replace("\\\\", "\\");
                    if (Directory.Exists(libPath) && !paths.Any(p => string.Equals(p, libPath, StringComparison.OrdinalIgnoreCase)))
                        paths.Add(libPath);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceWarning($"Failed to parse libraryfolders.vdf: {ex.Message}");
            }
        }

        return paths;
    }

    /// <summary>
    /// Validates that the given path is (or contains) a Terraria Content folder
    /// by checking for known Terraria assets like Images/Tiles_0.xnb.
    /// </summary>
    public static bool DirectoryHasContentFolder(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
            return false;

        // Check if path itself is a Content folder with Terraria assets
        if (File.Exists(Path.Combine(path, "Images", "Tiles_0.xnb")))
            return true;

        // Check if path contains a Content subfolder with Terraria assets
        var contentSub = Path.Combine(path, "Content");
        return Directory.Exists(contentSub) &&
               File.Exists(Path.Combine(contentSub, "Images", "Tiles_0.xnb"));
    }
}
