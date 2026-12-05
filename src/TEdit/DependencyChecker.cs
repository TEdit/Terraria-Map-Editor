using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Win32;
using System.Diagnostics;
using System.Collections.Generic;
using TEdit.Configuration;

namespace TEdit;

public static class DependencyChecker
{
    public const string REGISTRY_DOTNET = @"SOFTWARE\Microsoft\.NETFramework\policy\v4.0";
    public const string REGISTRY_XNA = @"Software\Microsoft\XNA\Framework\v4.0";
    public static string PathToContent;
    public static string PathToWorlds;
    public static string PathToSteamWorlds;

    public static void CheckPaths()
    {
        string path = UserSettingsService.Current.TerrariaPath;
        int? steamUserId = UserSettingsService.Current.SteamUserId ?? App.AppConfig?.SteamUserId;

        // if hard coded in appSettings.yaml try that location first
        if (!string.IsNullOrWhiteSpace(App.AppConfig?.TerrariaContentPath))
        {
            if (Directory.Exists(App.AppConfig.TerrariaContentPath))
                path = App.AppConfig.TerrariaContentPath;
        }

        // if the folder is missing or doesn't contain Terraria content, reset.
        if (!DirectoryHasContentFolder(path))
        {
            UserSettingsService.Current.TerrariaPath = null;
            path = string.Empty;
        }

        // SBLogic - attempt to find GOG version
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\GOG.com\Games\1207665503\"))
            {
                if (key?.GetValue("PATH") is string installPath && !string.IsNullOrWhiteSpace(installPath))
                    path = Path.Combine(installPath, "Content");
            }
        }

        // find steam
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            // try with dionadar's fix
            using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam App 105600"))
            {
                if (key?.GetValue("InstallLocation") is string installPath && !string.IsNullOrWhiteSpace(installPath))
                    path = Path.Combine(installPath, "Content");
            }
        }

        // if that fails, try steam path
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\\Valve\\Steam"))
            {
                if (key != null)
                    path = key.GetValue("SteamPath") as string;
            }

            //no steam key, let's try steam in program files
            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
            {
                path = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
                path = Path.Combine(path, "Steam");
            }

            path = Path.Combine(path, "steamapps", "common", "terraria", "Content");
        }

        // if that fails, try steam path - the long way
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\\Valve\\Steam"))
            {
                if (key != null)
                {
                    path = key.GetValue("InstallPath") as string;
                }
                else
                {
                    using (RegistryKey key2 = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\\WOW6432Node\\Valve\\Steam"))
                    {
                        if (key2 != null)
                            path = key2.GetValue("InstallPath") as string;
                    }
                }


                //no steam key, let's try steam in program files
                if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
                {
                    var vdfFile = Path.Combine(path, "steamapps", "libraryfolders.vdf");

                    using (var file = File.Open(vdfFile, FileMode.Open, FileAccess.Read, FileShare.Read))
                    using (TextReader tr = new StreamReader(file))
                    {
                        var libraryPaths = new List<string>();
                        string line = null;
                        bool foundPath = false;
                        while ((line = tr.ReadLine()) != null && !foundPath)
                        {
                            if (!string.IsNullOrWhiteSpace(line))
                            {
                                var split = line.Split(new char[] { '\t' }, StringSplitOptions.RemoveEmptyEntries);
                                foreach (var item in split)
                                {
                                    var trimmed = item.Trim('\"').Replace("\\\\", "\\");
                                    if (Directory.Exists(trimmed))
                                    {

                                        var testpath = Path.Combine(trimmed, "steamapps", "common", "terraria", "Content");
                                        if (Directory.Exists(testpath))
                                        {
                                            path = testpath;
                                            foundPath = true;
                                            break;
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }




        }

        // ug...we still don't have a path. Prompt the user.
        if (!Directory.Exists(path))
        {
            string tempPath = BrowseForTerraria();

            bool retry = true;
            while (!DirectoryHasContentFolder(tempPath) && retry)
            {
                if (MessageBox.Show(
                    string.Format(Properties.Language.dialog_error_terriaria_folder_message, path),
                    Properties.Language.dialog_error_terriaria_folder_title,
                    MessageBoxButtons.RetryCancel, MessageBoxIcon.Error) == DialogResult.Retry)
                {
                    tempPath = BrowseForTerraria();
                }
                else
                {
                    retry = false;
                }
            }
            path = DirectoryHasContentFolder(Path.Combine(tempPath, "Content"))
                ? Path.Combine(tempPath, "Content")
                : tempPath;
            UserSettingsService.Current.TerrariaPath = path;
        }

        if (!string.IsNullOrWhiteSpace(path) && path.IndexOf("Content", StringComparison.OrdinalIgnoreCase) < 0)
        {
            path = Path.Combine(path, "Content");
        }

        try
        {
            if (!string.IsNullOrWhiteSpace(path) && DirectoryHasContentFolder(path))
            {
                path = Path.GetFullPath(path);
                PathToContent = path;
            }
        }
        catch (Exception ex)
        {
            ErrorLogging.LogException(ex);
        }

        try
        {
            // Local worlds path: explicit setting, then autodetect
            string worldsPath = UserSettingsService.Current.WorldsPath;
            if (!string.IsNullOrWhiteSpace(worldsPath) && Directory.Exists(worldsPath))
                PathToWorlds = Path.GetFullPath(worldsPath);
            else
                PathToWorlds = AutodetectLocalWorldsPath();

            // Steam cloud worlds path: explicit setting, then legacy SteamUserId, then autodetect
            string steamWorldsPath = UserSettingsService.Current.SteamWorldsPath;
            if (!string.IsNullOrWhiteSpace(steamWorldsPath) && Directory.Exists(steamWorldsPath))
                PathToSteamWorlds = Path.GetFullPath(steamWorldsPath);
            else if (steamUserId != null)
                PathToSteamWorlds = GetPathToWorlds(steamUserId);
            else
            {
                string autoSteam = AutodetectSteamWorldsPath();
                if (!string.IsNullOrEmpty(autoSteam) && Directory.Exists(autoSteam))
                    PathToSteamWorlds = autoSteam;
            }
        }
        catch (Exception ex)
        {
            ErrorLogging.LogException(ex);
        }

    }

    /**
     *  TODO:  Update this to work with OS X
     */
    private static string GetPathToWorlds(int? steamUserId)
    {
        //  Are we editing Steam Cloud worlds?
        if (steamUserId != null)
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\\Valve\\Steam"))
            {
                if (key != null)
                {
                    string steamPath = key.GetValue("SteamPath") as string;
                    if (!string.IsNullOrEmpty(steamPath))
                    {
                        string steamWorlds = Path.Combine(steamPath, "userdata");

                        //  No Steam UserID was specified; we'll guess it if there's only a single user
                        if (steamUserId == 0)
                        {
                            string[] userDirectories = Directory.GetDirectories(steamWorlds);

                            if (userDirectories.Length == 1)
                            {
                                steamUserId = Convert.ToInt32(Path.GetFileName(userDirectories[0]));
                            }
                        }

                        steamWorlds = Path.Combine(steamWorlds, steamUserId.ToString(), "105600", "remote", "worlds").Replace("/", "\\");

                        if (Directory.Exists(steamWorlds))
                        {
                            return Path.GetFullPath(steamWorlds);
                        }
                    }
                }
            }
        }

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), @"My Games\Terraria\Worlds");
    }

    /// <summary>
    /// Returns the Steam installation path from the registry, or null if not found.
    /// </summary>
    public static string GetSteamPath()
    {
        using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
        {
            if (key != null)
            {
                string steamPath = key.GetValue("SteamPath") as string;
                if (!string.IsNullOrEmpty(steamPath))
                    return steamPath.Replace("/", "\\");
            }
        }

        // Fallback: Program Files (x86)\Steam
        string fallback = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
        return Directory.Exists(fallback) ? fallback : null;
    }

    /// <summary>
    /// Enumerates all Steam user IDs that have Terraria cloud world files.
    /// Returns (steamUserId, worldsFolderPath) pairs.
    /// </summary>
    public static List<(string UserId, string WorldsPath)> GetAllSteamCloudWorldPaths()
    {
        var results = new List<(string, string)>();
        string steamPath = GetSteamPath();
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

    /// <summary>
    /// Returns the local (My Documents) Terraria worlds path.
    /// </summary>
    public static string AutodetectLocalWorldsPath()
    {
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            @"My Games\Terraria\Worlds");
    }

    /// <summary>
    /// Autodetects the Steam Cloud worlds path. Returns empty string if not found.
    /// </summary>
    public static string AutodetectSteamWorldsPath()
    {
        var steamPaths = GetAllSteamCloudWorldPaths();
        if (steamPaths.Count == 1)
            return steamPaths[0].WorldsPath;
        if (steamPaths.Count > 1)
            return steamPaths[0].WorldsPath;
        return "";
    }

    /// <summary>
    /// Autodetects the Steam Workshop content path for tModLoader (app 1281930).
    /// Searches all Steam library folders via libraryfolders.vdf.
    /// Returns the workshop content path, or empty string if not found.
    /// </summary>
    public static string AutodetectSteamWorkshopPath()
    {
        try
        {
            foreach (var libraryPath in GetSteamLibraryPaths())
            {
                string workshopPath = Path.Combine(libraryPath, "steamapps", "workshop", "content", "1281930");
                if (Directory.Exists(workshopPath))
                    return Path.GetFullPath(workshopPath);
            }
        }
        catch (Exception ex)
        {
            ErrorLogging.LogWarn($"Failed to autodetect Steam workshop path: {ex.Message}");
        }

        return "";
    }

    /// <summary>
    /// Reads Steam's libraryfolders.vdf to find all Steam library paths.
    /// Falls back to registry SteamPath if vdf is not found.
    /// </summary>
    private static List<string> GetSteamLibraryPaths()
    {
        var paths = new List<string>();

        string steamPath = GetSteamPath();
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
                ErrorLogging.LogWarn($"Failed to parse libraryfolders.vdf: {ex.Message}");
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

    private static string BrowseForTerraria()
    {
        FolderBrowserDialog fbd = new FolderBrowserDialog();
        fbd.Description = Properties.Language.dialog_locate_terraria_folder;
        fbd.ShowNewFolderButton = false;
        if (fbd.ShowDialog() == DialogResult.OK)
        {
            return fbd.SelectedPath;

        }

        return null;
    }

    public static string HKLM_GetString(string path, string key)
    {
        try
        {
            RegistryKey rk = Registry.LocalMachine.OpenSubKey(path);
            if (rk == null) return "";
            return (string)rk.GetValue(key);
        }
        catch { return ""; }
    }

    public static string GetOsVersion()
    {
        string ProductName = HKLM_GetString(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "ProductName");
        string CSDVersion = HKLM_GetString(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CSDVersion");
        if (ProductName != "")
        {
            return (ProductName.StartsWith("Microsoft") ? "" : "Microsoft ") + ProductName +
                        (CSDVersion != "" ? " " + CSDVersion : "");
        }
        return "";
    }

    internal static string GetDotNetVersion()
    {
        const string subkey = @"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full\";

        using (var ndpKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32).OpenSubKey(subkey))
        {
            if (ndpKey != null && ndpKey.GetValue("Release") != null)
            {
                return $".NET Framework Version: {CheckFor45PlusVersion((int)ndpKey.GetValue("Release"))}";
            }
            else
            {
                return ".NET Framework Version 4.5 or later is not detected.";
            }
        }

        // Checking the version using >= enables forward compatibility.
        string CheckFor45PlusVersion(int releaseKey)
        {
            if (releaseKey >= 528040)
                return "4.8 or later";
            if (releaseKey >= 461808)
                return "4.7.2";
            if (releaseKey >= 461308)
                return "4.7.1";
            if (releaseKey >= 460798)
                return "4.7";
            if (releaseKey >= 394802)
                return "4.7.1";
            if (releaseKey >= 394254)
                return "4.7.1";
            if (releaseKey >= 393295)
                return "4.6";
            if (releaseKey >= 379893)
                return "4.5.4";
            if (releaseKey >= 378675)
                return "4.5.4";
            if (releaseKey >= 378389)
                return "4.5";
            // This code should never execute. A non-null release key should mean
            // that 4.5 or later is installed.
            return "No 4.5 or later version detected";
        }
    }

    public static int GetDirectXMajorVersion()
    {
        int directxMajorVersion = 0;

        var OSVersion = Environment.OSVersion;

        // if Windows Vista or later
        if (OSVersion.Version.Major >= 6)
        {
            // if Windows 7 or later
            if (OSVersion.Version.Major > 6 || OSVersion.Version.Minor >= 1)
            {
                directxMajorVersion = 11;
            }
            // if Windows Vista
            else
            {
                directxMajorVersion = 10;
            }
        }
        // if Windows XP or earlier.
        else
        {
            using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\DirectX"))
            {
                string versionStr = key.GetValue("Version") as string;
                if (!string.IsNullOrEmpty(versionStr))
                {
                    var versionComponents = versionStr.Split('.');
                    if (versionComponents.Length > 1)
                    {
                        int directXLevel;
                        if (int.TryParse(versionComponents[1], out directXLevel))
                        {
                            directxMajorVersion = directXLevel;
                        }
                    }
                }
            }
        }

        return directxMajorVersion;
    }

    public static bool VerifyTerraria()
    {
        return Directory.Exists(PathToContent);
    }

    public static string GetTerrariaVersion()
    {
        string version = null;
        try
        {
            string terrariaExePath = Directory.GetParent(PathToContent).FullName + "\\Terraria.exe";
            version = FileVersionInfo.GetVersionInfo(terrariaExePath).FileVersion;
        }
        catch { /*no message*/}
        return version;
    }

}
