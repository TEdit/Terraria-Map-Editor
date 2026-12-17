using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Android.Content.PM;
using Android.OS;
using Android.Util;
using Moe.Shizuku.Server;
using Rikka.Shizuku;
using TEdit.Properties;
using ShizukuApi = Rikka.Shizuku.Shizuku;

namespace TEdit5.Android.Services;

internal sealed record ShizukuWorldFile(
    string RemotePath,
    string Name,
    long SizeBytes,
    long ModifiedEpochSeconds,
    string FolderLabel);

internal sealed class ShizukuMirrorEntry
{
    public string RemotePath { get; set; } = string.Empty;
    public string LocalPath { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public long ModifiedEpochSeconds { get; set; }
}

/// <summary>
/// Direct Android/data (Terraria Worlds / Players / TEditSch) access via Shizuku IShizukuService.
/// Falls back cleanly when Shizuku is not running or not installed.
/// </summary>
internal static class ShizukuStorageService
{
    private const int RequestCode = 9001;
    private const int DefaultMaxRemoteBackups = 5;

    private static string PrimaryExternalRoot
    {
        get
        {
            try
            {
                #pragma warning disable CA1422
                var path = global::Android.OS.Environment.ExternalStorageDirectory?.AbsolutePath;
                #pragma warning restore CA1422
                if (!string.IsNullOrWhiteSpace(path))
                    return path.TrimEnd('/');
            }
            catch { }
            return "/storage/emulated/0";
        }
    }

    private static string[] GetSearchRoots(string folderName)
    {
        string root = PrimaryExternalRoot;
        return
        [
            // Global Terraria
            $"{root}/Android/data/com.and.games505.TerrariaPaid/files/{folderName}",
            $"{root}/Android/data/com.and.games505.TerrariaPaid/{folderName}",
            $"{root}/Android/data/com.and.games505.Terraria/files/{folderName}",
            $"{root}/Android/data/com.and.games505.Terraria/{folderName}",
            // CN Terraria (XD / TapTap / iDreamSky / legacy)
            $"{root}/Android/data/com.xd.terraria",
            $"{root}/Android/data/com.idreamsky.terraria",
            $"{root}/Android/data/com.tencent.tmgp.idreamsky.terraria",
            // External / Documents fallback
            $"{root}/Documents/My Games/Terraria",
            $"{root}/Terraria"
        ];
    }

    public static bool IsBinderAlive
    {
        get
        {
            try { return ShizukuApi.PingBinder(); }
            catch { return false; }
        }
    }

    public static bool HasPermission
    {
        get
        {
            try { return IsBinderAlive && ShizukuApi.CheckSelfPermission() == (int)Permission.Granted; }
            catch { return false; }
        }
    }

    public static async Task<(bool Ready, string? Error)> EnsurePermissionAsync()
    {
        try
        {
            if (!IsBinderAlive)
                return (false, Language.android_shizuku_not_running);

            if (HasPermission)
                return (true, null);

            if (ShizukuApi.IsPreV11)
                return (false, Language.android_shizuku_too_old);

            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var listener = new PermissionListener(tcs);
            ShizukuApi.AddRequestPermissionResultListener(listener);
            try
            {
                ShizukuApi.RequestPermission(RequestCode);
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                using var reg = cts.Token.Register(() => tcs.TrySetResult(false));
                bool granted = await tcs.Task.ConfigureAwait(false);
                return granted
                    ? (true, null)
                    : (false, Language.android_shizuku_denied);
            }
            finally
            {
                try { ShizukuApi.RemoveRequestPermissionResultListener(listener); }
                catch { }
            }
        }
        catch (Exception ex)
        {
            Log.Warn("TEditShizuku", $"EnsurePermissionAsync failed: {ex.Message}");
            return (false, Language.android_shizuku_not_running);
        }
    }

    public static Task<List<ShizukuWorldFile>> ScanTerrariaWorldsAsync() => Task.Run(() =>
        // Scan explicit CN/Global/Documents roots AND dynamically discover any Terraria package
        // under Android/data (including XD CN account-ID subfolders and paired .twld sidecars).
        ScanTerrariaFiles(
            GetSearchRoots("Worlds"),
            "\\( -iname '*.wld' -o -iname '*.wld.bak' -o -iname '*.wld.bak2' -o -iname '*.wld.TEdit' -o -iname '*.wld.TEdit.[0-9]*' -o -iname '*.twld' -o -iname '*.twld.bak' -o -iname '*.twld.bak2' -o -iname '*.twld.TEdit' -o -iname '*.twld.TEdit.[0-9]*' \\)"));

    public static Task<List<ShizukuWorldFile>> ScanTerrariaPlayersAsync() => Task.Run(() =>
        ScanTerrariaFiles(GetSearchRoots("Players"), "-iname '*.plr'"));

    private static List<ShizukuWorldFile> ScanTerrariaFiles(string[] roots, string fileFilter)
    {
        var results = new List<ShizukuWorldFile>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        var script = new StringBuilder();
        script.Append("for d in ");
        foreach (var dir in roots)
            script.Append(ShellQuote(dir)).Append(' ');
        script.Append("; do ");
        script.Append("if [ -d \"$d\" ]; then ");
        script.Append($"find \"$d\" -maxdepth 6 -type f {fileFilter} -exec stat -c '%s|%Y|%n' {{}} + 2>/dev/null; ");
        script.Append("fi; done; ");
        script.Append($"for base in {ShellQuote(PrimaryExternalRoot + "/Android/data")} /storage/emulated/*/Android/data; do ");
        script.Append("if [ -d \"$base\" ]; then ");
        script.Append("for pkg in \"$base\"/*; do ");
        script.Append("n=\"${pkg##*/}\"; ");
        script.Append("case \"$n\" in *terraria*|*Terraria*|*TERRARIA*|*idreamsky*|com.xd.tr*) ");
        script.Append($"find \"$pkg\" -maxdepth 6 -type f {fileFilter} -exec stat -c '%s|%Y|%n' {{}} + 2>/dev/null ;; ");
        script.Append("esac; done; fi; done");

        var (exitCode, stdout, stderr) = RunShellText(script.ToString());
        if (exitCode != 0 && string.IsNullOrWhiteSpace(stdout))
        {
            Log.Warn("TEditShizuku", $"Scan files exited {exitCode}: {stderr}");
            throw new IOException(string.Format(Language.android_shizuku_io_error, exitCode));
        }

        foreach (var raw in stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = raw.Split('|', 3);
            if (parts.Length != 3) continue;
            if (!long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out long size))
                size = 0;
            if (!long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out long mtime))
                mtime = 0;
            string remotePath = parts[2].Trim();
            if (string.IsNullOrEmpty(remotePath) || !seen.Add(remotePath)) continue;
            if (remotePath.Contains("/cache/", StringComparison.OrdinalIgnoreCase) ||
                remotePath.Contains("/temp/", StringComparison.OrdinalIgnoreCase))
                continue;

            string name = Path.GetFileName(remotePath);
            string folderLabel = ClassifyFolderLabel(remotePath);
            results.Add(new ShizukuWorldFile(remotePath, name, size, mtime, folderLabel));
        }

        results.Sort((a, b) => string.Compare(a.RemotePath, b.RemotePath, StringComparison.OrdinalIgnoreCase));
        return results;
    }

    internal static string ClassifyFolderLabel(string remotePath)
    {
        if (remotePath.Contains("com.xd.terraria", StringComparison.OrdinalIgnoreCase) ||
            remotePath.Contains("com.xd.tr", StringComparison.OrdinalIgnoreCase))
            return Language.android_badge_cn_xd;
        if (remotePath.Contains("idreamsky", StringComparison.OrdinalIgnoreCase))
            return Language.android_badge_cn_legacy;
        if (remotePath.Contains("TerrariaPaid", StringComparison.OrdinalIgnoreCase))
            return Language.android_badge_global_paid;
        if (remotePath.Contains("com.and.games505.Terraria", StringComparison.OrdinalIgnoreCase))
            return Language.android_badge_global;
        if (remotePath.Contains("Android/data", StringComparison.OrdinalIgnoreCase))
            return Language.android_badge_android_data;
        return Language.android_badge_local_docs;
    }

    private static string CompactRemotePath(string remotePath)
    {
        string prefix = PrimaryExternalRoot + "/";
        if (remotePath.StartsWith(prefix, StringComparison.Ordinal))
            return "/" + remotePath[prefix.Length..];
        return remotePath.Replace("/storage/emulated/0/", "/", StringComparison.Ordinal);
    }

    private static string FormatSourceTag(string remotePath)
    {
        string badge = ClassifyFolderLabel(remotePath);
        string compact = CompactRemotePath(remotePath);

        // Extract TapTap/XD numeric account segment if present (e.g. .../com.xd.terraria/files/123456/Worlds/...)
        var segs = compact.Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < segs.Length; i++)
        {
            if (segs[i].Contains("com.xd.", StringComparison.OrdinalIgnoreCase))
            {
                for (int j = i + 1; j < segs.Length; j++)
                {
                    if (segs[j].Length >= 4 && segs[j].All(char.IsDigit))
                        return $"{badge} · {string.Format(Language.android_account_tag, segs[j])}";
                }
                break;
            }
        }
        return badge;
    }

    internal static string FormatDisplaySource(string remotePath) =>
        $"[{FormatSourceTag(remotePath)}]";

    /// <summary>
    /// Incrementally mirrors Android/data Terraria worlds &amp; backups into a local directory so
    /// desktop WorldExplorerDialog (titles, sizes, versions, favorites, backups, minimap preview) works directly.
    /// </summary>
    public static async Task<(Dictionary<string, string> LocalToRemote, string SummaryFolder)> SyncWorldsToMirrorAsync(
        string mirrorDir,
        string manifestPath,
        CancellationToken ct = default,
        IReadOnlySet<string>? protectedLocalPaths = null)
    {
        Directory.CreateDirectory(mirrorDir);
        var manifest = LoadManifest(manifestPath);
        var byRemote = new Dictionary<string, ShizukuMirrorEntry>(StringComparer.Ordinal);
        foreach (var entry in manifest)
        {
            if (!string.IsNullOrEmpty(entry.RemotePath))
                byRemote[entry.RemotePath] = entry;
        }

        var remoteFiles = await ScanTerrariaWorldsAsync().ConfigureAwait(false);
        if (remoteFiles.Count == 0 && manifest.Count > 0)
            throw new IOException(Language.android_shizuku_no_worlds);

        var usedLocalNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var updatedManifest = new List<ShizukuMirrorEntry>(remoteFiles.Count);
        var localToRemote = new Dictionary<string, string>(StringComparer.Ordinal);
        var remoteFolders = new List<string>();
        var seenFolders = new HashSet<string>(StringComparer.Ordinal);

        // Assign a stable per-directory prefix whenever directories would collide so .wld/.twld and backups stay paired.
        var dirTags = new Dictionary<string, string>(StringComparer.Ordinal);
        var seenBaseNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int tagCounter = 1;
        foreach (var group in remoteFiles.GroupBy(r => Path.GetDirectoryName(r.RemotePath)?.Replace('\\', '/') ?? "", StringComparer.Ordinal))
        {
            if (seenFolders.Add(group.Key) && !string.IsNullOrEmpty(group.Key))
                remoteFolders.Add(CompactRemotePath(group.Key));

            bool collides = false;
            var groupBases = new List<string>();
            foreach (var rf in group)
            {
                string baseName = StripBackupExtensions(rf.Name);
                groupBases.Add(baseName);
                if (seenBaseNames.Contains(baseName))
                    collides = true;
            }
            if (collides)
                dirTags[group.Key] = $"s{tagCounter++}";
            foreach (var b in groupBases)
                seenBaseNames.Add(b);
        }

        foreach (var rf in remoteFiles)
        {
            ct.ThrowIfCancellationRequested();

            string parentDir = Path.GetDirectoryName(rf.RemotePath)?.Replace('\\', '/') ?? "";
            string localPath;
            if (byRemote.TryGetValue(rf.RemotePath, out var prev) &&
                !dirTags.ContainsKey(parentDir) &&
                usedLocalNames.Add(Path.GetFileName(prev.LocalPath)))
            {
                localPath = prev.LocalPath;
            }
            else
            {
                string candidateName = dirTags.TryGetValue(parentDir, out var tag)
                    ? $"{tag}_{rf.Name}"
                    : rf.Name;
                if (!usedLocalNames.Add(candidateName))
                    candidateName = $"s{tagCounter++}_{rf.Name}";
                localPath = Path.Combine(mirrorDir, candidateName);
            }

            bool isProtected = protectedLocalPaths != null && protectedLocalPaths.Contains(localPath);
            bool upToDate = isProtected || (prev != null &&
                            File.Exists(localPath) &&
                            prev.SizeBytes == rf.SizeBytes &&
                            prev.ModifiedEpochSeconds == rf.ModifiedEpochSeconds &&
                            new FileInfo(localPath).Length == rf.SizeBytes);

            if (!upToDate)
            {
                await PullFileAsync(rf.RemotePath, localPath).ConfigureAwait(false);
                if (rf.ModifiedEpochSeconds > 0)
                {
                    try
                    {
                        File.SetLastWriteTimeUtc(localPath,
                            DateTimeOffset.FromUnixTimeSeconds(rf.ModifiedEpochSeconds).UtcDateTime);
                    }
                    catch { }
                }
            }

            updatedManifest.Add(new ShizukuMirrorEntry
            {
                RemotePath = rf.RemotePath,
                LocalPath = localPath,
                SizeBytes = isProtected && prev != null ? prev.SizeBytes : rf.SizeBytes,
                ModifiedEpochSeconds = isProtected && prev != null ? prev.ModifiedEpochSeconds : rf.ModifiedEpochSeconds
            });
            localToRemote[localPath] = rf.RemotePath;
        }

        // Remove stale tracked files AND any orphaned/partial files left in mirrorDir (preserving open docs).
        var activeLocals = new HashSet<string>(localToRemote.Keys, StringComparer.Ordinal);
        try
        {
            foreach (var existing in Directory.EnumerateFiles(mirrorDir))
            {
                if (!activeLocals.Contains(existing) &&
                    (protectedLocalPaths == null || !protectedLocalPaths.Contains(existing)))
                {
                    try { File.Delete(existing); }
                    catch (Exception ex) { Log.Warn("TEditShizuku", $"Failed to delete orphan mirror file {Path.GetFileName(existing)}: {ex.Message}"); }
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn("TEditShizuku", $"Mirror orphan sweep failed: {ex.Message}");
        }

        SaveManifest(manifestPath, updatedManifest);

        var folderTags = remoteFolders.Select(FormatSourceTag).Distinct(StringComparer.Ordinal).ToList();
        string summary = remoteFolders.Count switch
        {
            0 => Language.android_shizuku_no_worlds,
            1 => string.Format(Language.android_shizuku_single_folder, folderTags[0]),
            _ => string.Format(Language.android_shizuku_multi_folders, remoteFolders.Count, string.Join(" / ", folderTags))
        };
        return (localToRemote, summary);
    }

    private static string StripBackupExtensions(string fileName)
    {
        string name = fileName;
        if (name.EndsWith(".bak2", StringComparison.OrdinalIgnoreCase))
            name = name[..^5];
        else if (name.EndsWith(".bak", StringComparison.OrdinalIgnoreCase))
            name = name[..^4];
        else
        {
            int teditIdx = name.IndexOf(".TEdit", StringComparison.OrdinalIgnoreCase);
            if (teditIdx > 0) name = name[..teditIdx];
        }
        // Treat .wld and .twld as the same logical world base name so they never split across prefixes.
        if (name.EndsWith(".twld", StringComparison.OrdinalIgnoreCase))
            return name[..^5] + ".wld";
        return name;
    }

    public static void UpdateManifestEntry(
        string manifestPath,
        string localPath,
        string remotePath,
        (long SizeBytes, long ModifiedEpochSeconds)? remoteStat = null)
    {
        try
        {
            long size;
            long epoch;
            if (remoteStat is { } stat && stat.SizeBytes >= 0 && stat.ModifiedEpochSeconds > 0)
            {
                size = stat.SizeBytes;
                epoch = stat.ModifiedEpochSeconds;
            }
            else
            {
                var info = new FileInfo(localPath);
                if (!info.Exists) return;
                size = info.Length;
                epoch = new DateTimeOffset(info.LastWriteTimeUtc).ToUnixTimeSeconds();
            }

            var list = LoadManifest(manifestPath);
            list.RemoveAll(m => string.Equals(m.RemotePath, remotePath, StringComparison.Ordinal) ||
                                string.Equals(m.LocalPath, localPath, StringComparison.Ordinal));
            list.Add(new ShizukuMirrorEntry
            {
                RemotePath = remotePath,
                LocalPath = localPath,
                SizeBytes = size,
                ModifiedEpochSeconds = epoch
            });
            SaveManifest(manifestPath, list);
        }
        catch (Exception ex)
        {
            Log.Warn("TEditShizuku", $"UpdateManifestEntry failed: {ex.Message}");
        }
    }

    public static ShizukuMirrorEntry? FindManifestEntry(string manifestPath, string remotePath)
    {
        try
        {
            return LoadManifest(manifestPath)
                .FirstOrDefault(m => string.Equals(m.RemotePath, remotePath, StringComparison.Ordinal));
        }
        catch
        {
            return null;
        }
    }

    public static Task<(long SizeBytes, long ModifiedEpochSeconds)?> TryGetRemoteStatAsync(string remotePath) => Task.Run(() =>
    {
        try
        {
            var (exit, stdout, _) = RunShellText($"stat -c '%s|%Y' {ShellQuote(remotePath)} 2>/dev/null");
            if (exit != 0 || string.IsNullOrWhiteSpace(stdout)) return ((long, long)?)null;
            var parts = stdout.Trim().Split('|', 2);
            if (parts.Length == 2 &&
                long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out long size) &&
                long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out long mtime))
                return (size, mtime);
            return ((long, long)?)null;
        }
        catch
        {
            return ((long, long)?)null;
        }
    });

    private static void AppendBackupCommands(StringBuilder sb, string remotePath, int maxBackups)
    {
        int keep = Math.Clamp(maxBackups, 1, 20);
        string baseBak = $"{remotePath}.TEdit";
        sb.Append($"if [ -f {ShellQuote(remotePath)} ]; then ");
        for (int i = keep - 1; i >= 1; i--)
        {
            string src = i == 1 ? baseBak : $"{baseBak}.{i - 1}";
            string dst = $"{baseBak}.{i}";
            sb.Append($"if [ -f {ShellQuote(src)} ]; then mv -f {ShellQuote(src)} {ShellQuote(dst)}; fi; ");
        }
        sb.Append($"cp -p {ShellQuote(remotePath)} {ShellQuote(baseBak)}; ");
        sb.Append("fi; ");
    }

    public static Task CommitStagedPairAsync(
        string remoteWorldPath,
        string stagedWorldPath,
        string? remoteSidecarPath,
        string? stagedSidecarPath,
        int maxBackups = DefaultMaxRemoteBackups) => Task.Run(() =>
    {
        var sb = new StringBuilder();
        sb.Append("set -e; ");
        AppendBackupCommands(sb, remoteWorldPath, maxBackups);
        if (!string.IsNullOrEmpty(remoteSidecarPath) && !string.IsNullOrEmpty(stagedSidecarPath))
            AppendBackupCommands(sb, remoteSidecarPath, maxBackups);

        sb.Append($"mv -f {ShellQuote(stagedWorldPath)} {ShellQuote(remoteWorldPath)}; ");
        if (!string.IsNullOrEmpty(remoteSidecarPath) && !string.IsNullOrEmpty(stagedSidecarPath))
        {
            string worldBackup = $"{remoteWorldPath}.TEdit";
            sb.Append($"if ! mv -f {ShellQuote(stagedSidecarPath)} {ShellQuote(remoteSidecarPath)}; then ");
            sb.Append($"if [ -f {ShellQuote(worldBackup)} ]; then cp -p {ShellQuote(worldBackup)} {ShellQuote(remoteWorldPath)} || true; fi; ");
            sb.Append("exit 1; fi; ");
        }

        var (exit, _, stderr) = RunShellText(sb.ToString());
        if (exit != 0)
        {
            Log.Warn("TEditShizuku", $"Atomic commit failed for {remoteWorldPath} (exit {exit}): {stderr}");
            throw new IOException(string.Format(Language.android_shizuku_io_error, exit));
        }
    });

    public static Task EnsureRemoteDirectoryAsync(string remoteDir) => Task.Run(() =>
    {
        var (exit, _, stderr) = RunShellText($"mkdir -p {ShellQuote(remoteDir)}");
        if (exit != 0)
        {
            Log.Warn("TEditShizuku", $"mkdir -p failed for {remoteDir} (exit {exit}): {stderr}");
            throw new IOException(string.Format(Language.android_shizuku_io_error, exit));
        }
    });

    public static Task TryDeleteRemoteFilesAsync(params string[] remotePaths) => Task.Run(() =>
    {
        try
        {
            if (remotePaths.Length == 0 || !IsBinderAlive) return;
            var sb = new StringBuilder();
            foreach (var p in remotePaths)
            {
                if (!string.IsNullOrWhiteSpace(p))
                    sb.Append($"rm -f {ShellQuote(p)}; ");
            }
            if (sb.Length > 0)
                RunShellText(sb.ToString());
        }
        catch { }
    });

    private static List<ShizukuMirrorEntry> LoadManifest(string manifestPath)
    {
        try
        {
            if (!File.Exists(manifestPath)) return [];
            return JsonSerializer.Deserialize<List<ShizukuMirrorEntry>>(File.ReadAllText(manifestPath)) ?? [];
        }
        catch (Exception ex)
        {
            Log.Warn("TEditShizuku", $"LoadManifest failed: {ex.Message}");
            return [];
        }
    }

    private static void SaveManifest(string manifestPath, List<ShizukuMirrorEntry> entries)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(manifestPath)!);
            string tmp = manifestPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(entries));
            File.Move(tmp, manifestPath, overwrite: true);
        }
        catch (Exception ex)
        {
            Log.Warn("TEditShizuku", $"SaveManifest failed: {ex.Message}");
        }
    }

    public static Task PullFileAsync(string remotePath, string localDestPath) => Task.Run(() =>
    {
        var service = RequireShizukuService();
        string cmd = $"cat {ShellQuote(remotePath)}";
        var proc = service.NewProcess(["sh", "-c", cmd], null, null)
            ?? throw new IOException(Language.android_shizuku_not_running);
        string tmp = localDestPath + ".part";
        Task<string>? errTask = null;
        try
        {
            // Drain stderr concurrently to prevent pipe buffer deadlocks.
            errTask = Task.Run(() => ReadStreamText(proc.ErrorStream));
            using (var pfd = proc.InputStream ?? throw new IOException(Language.android_shizuku_not_running))
            using (var input = new ParcelFileDescriptor.AutoCloseInputStream(pfd))
            using (var output = File.Create(tmp))
            {
                var buffer = new byte[65536];
                int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                    output.Write(buffer, 0, read);
            }

            string err = errTask.GetAwaiter().GetResult();
            int code = proc.WaitFor();
            if (code != 0)
            {
                Log.Warn("TEditShizuku", $"Read failed for {remotePath} (exit {code}): {err}");
                throw new IOException(string.Format(Language.android_shizuku_io_error, code));
            }

            File.Move(tmp, localDestPath, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            throw;
        }
        finally
        {
            try { proc.Destroy(); } catch { }
            if (errTask != null) { try { errTask.GetAwaiter().GetResult(); } catch { } }
        }
    });

    public static Task PushFileToStagingAsync(string localSrcPath, string remoteStagedPath) => Task.Run(() =>
    {
        var srcInfo = new FileInfo(localSrcPath);
        if (!srcInfo.Exists || srcInfo.Length <= 0)
            throw new IOException(string.Format(Language.android_shizuku_io_error, -1));

        var service = RequireShizukuService();
        string parent = Path.GetDirectoryName(remoteStagedPath)?.Replace('\\', '/') ?? PrimaryExternalRoot;
        string cmd = $"mkdir -p {ShellQuote(parent)} && rm -f {ShellQuote(remoteStagedPath)} && cat > {ShellQuote(remoteStagedPath)}";

        var proc = service.NewProcess(["sh", "-c", cmd], null, null)
            ?? throw new IOException(Language.android_shizuku_not_running);
        Task<string>? outTask = null;
        Task<string>? errTask = null;
        try
        {
            // Drain stdout & stderr concurrently while streaming stdin to avoid pipe deadlocks.
            outTask = Task.Run(() => ReadStreamText(proc.InputStream));
            errTask = Task.Run(() => ReadStreamText(proc.ErrorStream));
            using (var pfd = proc.OutputStream ?? throw new IOException(Language.android_shizuku_not_running))
            using (var output = new ParcelFileDescriptor.AutoCloseOutputStream(pfd))
            using (var input = File.OpenRead(localSrcPath))
            {
                var buffer = new byte[65536];
                int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                    output.Write(buffer, 0, read);
                output.Flush();
            }

            _ = outTask.GetAwaiter().GetResult();
            string err = errTask.GetAwaiter().GetResult();
            int code = proc.WaitFor();
            if (code != 0)
            {
                Log.Warn("TEditShizuku", $"Write failed for {remoteStagedPath} (exit {code}): {err}");
                throw new IOException(string.Format(Language.android_shizuku_io_error, code));
            }
        }
        finally
        {
            try { proc.Destroy(); } catch { }
            if (outTask != null) { try { outTask.GetAwaiter().GetResult(); } catch { } }
            if (errTask != null) { try { errTask.GetAwaiter().GetResult(); } catch { } }
        }
    });

    private static IShizukuService RequireShizukuService()
    {
        try
        {
            if (!IsBinderAlive)
                throw new IOException(Language.android_shizuku_not_running);
            var binder = ShizukuApi.Binder
                ?? throw new IOException(Language.android_shizuku_not_running);
            return IShizukuService.Stub.AsInterface(binder)
                ?? throw new IOException(Language.android_shizuku_not_running);
        }
        catch (IOException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Warn("TEditShizuku", $"RequireShizukuService failed: {ex.Message}");
            throw new IOException(Language.android_shizuku_not_running, ex);
        }
    }

    private static (int ExitCode, string Stdout, string Stderr) RunShellText(string script)
    {
        var service = RequireShizukuService();
        var proc = service.NewProcess(["sh", "-c", script], null, null)
            ?? throw new IOException(Language.android_shizuku_not_running);
        Task<string>? outTask = null;
        Task<string>? errTask = null;
        try
        {
            outTask = Task.Run(() => ReadStreamText(proc.InputStream));
            errTask = Task.Run(() => ReadStreamText(proc.ErrorStream));
            string stdout = outTask.GetAwaiter().GetResult();
            string stderr = errTask.GetAwaiter().GetResult();
            int exit = proc.WaitFor();
            return (exit, stdout, stderr);
        }
        finally
        {
            try { proc.Destroy(); } catch { }
            if (outTask != null) { try { outTask.GetAwaiter().GetResult(); } catch { } }
            if (errTask != null) { try { errTask.GetAwaiter().GetResult(); } catch { } }
        }
    }

    private static string ReadStreamText(ParcelFileDescriptor? pfd)
    {
        if (pfd == null) return string.Empty;
        using var input = new ParcelFileDescriptor.AutoCloseInputStream(pfd);
        using var ms = new MemoryStream();
        var buffer = new byte[4096];
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
            ms.Write(buffer, 0, read);
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static string ShellQuote(string value) =>
        "'" + value.Replace("'", "'\\''") + "'";

    private sealed class PermissionListener(TaskCompletionSource<bool> tcs)
        : Java.Lang.Object, ShizukuApi.IOnRequestPermissionResultListener
    {
        public void OnRequestPermissionResult(int requestCode, int grantResult)
        {
            if (requestCode == RequestCode)
                tcs.TrySetResult(grantResult == (int)Permission.Granted);
        }
    }
}
