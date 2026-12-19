using System.Text.Json;
using ReactiveUI.Builder;
using TEdit.Editor.Session;
using TEdit.Editor.Undo;
using TEdit.Scripting.Engine;
using TEdit.Scripting.Execution;
using TEdit.Terraria;
using TEdit.Terraria.IO;

namespace TEdit.Cli;

internal static class Program
{
    private const string Usage = """
        TEdit.Cli info <world> [--json]
        TEdit.Cli validate <world> [--json]
        TEdit.Cli run <script.js|script.lua> <world> (--out <new.wld> | --in-place) [--json]
        """;

    public static async Task<int> Main(string[] args)
    {
        bool json = args.Contains("--json");
        var output = Console.Out;
        // Keep library diagnostics and script logs out of the machine-readable result.
        Console.SetOut(Console.Error);
        if (args is ["--help"] or ["-h"])
        {
            output.WriteLine(Usage);
            return 0;
        }

        var options = args.ToList();
        options.Remove("--json");
        using var cancel = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancel.Cancel(); };
        try
        {
            var command = options.ToArray() switch
            {
                ["info" or "validate", var path] => new Command(options[0], path),
                ["run", var script, var path, "--out", var destination] => new Command("run", path, script, destination),
                ["run", var script, var path, "--in-place"] => new Command("run", path, script),
                _ => throw new ArgumentException(Usage)
            };
            var (text, data) = await ExecuteAsync(command, cancel.Token);
            output.WriteLine(json ? JsonSerializer.Serialize(data) : text);
            return 0;
        }
        catch (Exception ex)
        {
            var error = ex is OperationCanceledException ? "Canceled" : ex.Message;
            if (json && options is ["validate", _])
                output.WriteLine(JsonSerializer.Serialize(new { success = false, valid = false, error }));
            else if (json) output.WriteLine(JsonSerializer.Serialize(new { success = false, error }));
            else Console.Error.WriteLine(error);
            return ex is OperationCanceledException ? 130 : 1;
        }
    }

    private sealed record Command(string Name, string Path, string? Script = null, string? Destination = null);

    private static async Task<(string Text, object Data)> ExecuteAsync(Command command, CancellationToken token)
    {
        string path = Path.GetFullPath(command.Path);
        string? destination = command.Destination == null ? null : Path.GetFullPath(command.Destination);
        if (destination != null)
        {
            if (!destination.EndsWith(".wld", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Output must be a new .wld file.");
            if (!Directory.Exists(Path.GetDirectoryName(destination)))
                throw new DirectoryNotFoundException(Path.GetDirectoryName(destination));
            if (Path.Exists(destination) || Path.Exists(SessionFiles.SidecarPath(destination)))
                throw new IOException("Output world or sidecar already exists.");
        }

        var inPlace = command.Script != null && destination == null;
        if (inPlace && !path.EndsWith(".wld", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("In-place editing requires a .wld file.");
        IScriptEngine? engine = command.Script == null ? null : Path.GetExtension(command.Script).ToLowerInvariant() switch
        {
            ".js" => new JintScriptEngine(),
            ".lua" => new LuaScriptEngine(),
            _ => throw new ArgumentException("Expected a .js or .lua script.")
        };
        string? code = command.Script == null ? null : await File.ReadAllTextAsync(command.Script, token);

        RxAppBuilder.CreateReactiveUIBuilder().BuildApp();
        WorldConfiguration.Initialize();
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData,
            Environment.SpecialFolderOption.DoNotVerify);
        if (inPlace && string.IsNullOrEmpty(appData))
            throw new IOException("Cannot identify editor backups without an application data directory.");
        var data = Path.Combine(appData, "TEdit5");
        var files = new SessionFiles(Path.Combine(data, "autosave"), Path.Combine(data, "backups"),
            maxBackups: 10, snapshotOnOpen: false);
        var world = await LoadAsync(files, path, inPlace, token);
        token.ThrowIfCancellationRequested();
        if (command.Name == "validate") return ("Valid", new { success = true, valid = true });
        if (engine == null || code == null)
        {
            var info = new { success = true, title = world.Title, width = world.TilesWide, height = world.TilesHigh,
                version = world.Version, seed = world.Seed, modded = world.IsTModLoader };
            return ($"{info.title} ({info.width} x {info.height})\nVersion {info.version}\nSeed {info.seed}\nModded {info.modded}", info);
        }

        using var session = new EditorSession(world, new(), new TemporaryUndoStorage())
        {
            FilePath = path,
            OriginalBackupPath = files.Identify(path).OriginalBackupPath
        };
        WorldSave? save = null;
        if (inPlace && WorldSave.TryUnattended(session, out save) != SaveRefusal.None)
            throw new IOException("Cannot save a backup or changed world in place.");

        var service = new ScriptExecutionService(new CliScriptHost(session), session.Operations);
        var run = await service.ExecuteAsync(engine, code, new ScriptExecutionContext
        {
            AccessProfile = ScriptAccessProfile.LocalSidebar,
            CancellationToken = token,
            OnLog = Console.Error.WriteLine,
            OnWarn = Console.Error.WriteLine,
            OnError = Console.Error.WriteLine
        });
        token.ThrowIfCancellationRequested();
        if (!run.Script.Success) throw new InvalidOperationException(run.Script.Error);

        if (destination == null)
        {
            await files.SaveAsync(session, save!);
        }
        else
        {
            // Publish without replacing a world or companion created while the script ran.
            using var output = new WorldFiles(destination);
            await files.SaveAsync(session, WorldSave.SaveAs(session, output.StagedWorld));
            output.Publish(overwrite: false);
        }

        string saved = destination ?? path;
        return (saved, new { success = true, output = saved });
    }

    private static async Task<World> LoadAsync(SessionFiles files, string path, bool inPlace, CancellationToken token)
    {
        if (inPlace)
        {
            var result = await files.LoadAsync(path, unattended: true, cancellation: token);
            // Legacy modded worlds can pass unattended loading. Preserve the original pair.
            if (result.World?.IsTModLoader == true)
                throw new InvalidDataException("Use --out for a modded world.");
            return result.World ?? throw new InvalidDataException($"Cannot open world for editing ({result.Result}).");
        }

        // Inspection and export leave the source untouched, including modded worlds.
        var check = await World.ValidateWorldFileAsync(path);
        token.ThrowIfCancellationRequested();
        if (!check.IsValid || check.IsCorrupt || check.IsPreeminent)
            throw new InvalidDataException(check.Message ?? "Cannot load this world.");
        return await files.OpenAsync(path);
    }
}
