using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using TEdit.Properties;
using TEdit.Scripting;

namespace TEdit5.ViewModels.Scripting;

public sealed record ScriptLanguage(string Name, string Extension)
{
    public override string ToString() => Name;
}

public sealed record ScriptFile(string Name, string? Path = null)
{
    public bool IsLocal => Path != null;
    public override string ToString() => Name;
}

public sealed record ApiGroup(string Name, string Signatures);

/// <summary>One draft per workspace. Bundled examples are read from the WPF resources and saved as copies.</summary>
public sealed partial class ScriptingViewModel : ReactiveObject
{
    private const string ExamplePrefix = "TEdit5.Scripting.Examples.";
    private static readonly System.Reflection.Assembly Assembly = typeof(ScriptingViewModel).Assembly;
    private readonly ScriptFile[] _examples;
    private string _saved = "";
    private string _code = "";
    private string _query = "";
    private ScriptFile? _current;
    private ScriptLanguage _engine;

    public string DirectoryPath { get; }
    public IReadOnlyList<ScriptLanguage> Languages { get; } =
    [
        new(Language.ResourceManager.GetString("scripting_javascript", Language.Culture)!, ".js"),
        new(Language.ResourceManager.GetString("scripting_lua", Language.Culture)!, ".lua")
    ];

    [Reactive] private IReadOnlyList<ScriptFile> _scripts = [];
    [Reactive] private string _output = "";
    [Reactive] private bool _showApi;

    public ScriptingViewModel(string? directory = null)
    {
        DirectoryPath = directory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TEdit5", "Scripts");
        _engine = Languages[0];
        _examples = Assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith(ExamplePrefix, StringComparison.Ordinal))
            .Select(name => new ScriptFile(name[ExamplePrefix.Length..]))
            .Where(script => LanguageFor(script.Name) != null)
            .OrderBy(script => script.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        Refresh();
    }

    public ScriptLanguage Engine
    {
        get => _engine;
        set
        {
            if (value is null) return;
            this.RaiseAndSetIfChanged(ref _engine, value);
            this.RaisePropertyChanged(nameof(SavePath));
        }
    }

    public string Code
    {
        get => _code;
        set
        {
            this.RaiseAndSetIfChanged(ref _code, value ?? "");
            this.RaisePropertyChanged(nameof(IsModified));
        }
    }

    public string FileName => _current?.Name ?? Language.scripting_new_tooltip;
    public bool IsModified => Code != _saved;
    public string? SavePath => _current?.Path is { } path && LanguageFor(path) == Engine ? path : null;
    public string SuggestedName => Path.ChangeExtension(_current?.Name ?? $"script_{DateTime.Now:yyyyMMdd_HHmmss}", Engine.Extension);

    public string Query
    {
        get => _query;
        set
        {
            this.RaiseAndSetIfChanged(ref _query, value ?? "");
            this.RaisePropertyChanged(nameof(Api));
        }
    }

    public IEnumerable<ApiGroup> Api => ScriptApiMetadata.Modules.Select(module => new ApiGroup(module.Name,
        string.Join(Environment.NewLine, module.Methods.Select(method => $"{module.Name}.{method.Signature}")
            .Where(signature => signature.Contains(Query.Trim(), StringComparison.OrdinalIgnoreCase)))))
        .Where(group => group.Signatures.Length > 0);

    private ScriptLanguage? LanguageFor(string path) => Languages.FirstOrDefault(language =>
        language.Extension.Equals(Path.GetExtension(path), StringComparison.OrdinalIgnoreCase));

    public void Refresh()
    {
        try
        {
            var files = Directory.Exists(DirectoryPath)
                ? Directory.EnumerateFiles(DirectoryPath).Where(file => LanguageFor(file) != null)
                    .Order(StringComparer.OrdinalIgnoreCase).Select(path => new ScriptFile(Path.GetFileName(path), path))
                : [];
            Scripts = [.. files, .. _examples];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Scripts = _examples;
            ReportError(ex);
        }
    }

    public void ReportError(Exception error) => Output = string.Format(Language.scripting_error, error.Message);

    public void NewScript() => SetDraft(null, "");

    public async Task OpenAsync(ScriptFile file)
    {
        if (LanguageFor(file.Name) is not { } engine) throw new InvalidDataException(file.Name);
        using var reader = file.Path is { } path
            ? File.OpenText(path)
            : new StreamReader(Assembly.GetManifestResourceStream(ExamplePrefix + file.Name)
                ?? throw new FileNotFoundException(file.Name));
        var code = await reader.ReadToEndAsync();
        Engine = engine;
        SetDraft(file, code);
    }

    public async Task SaveAsync(string path)
    {
        if (LanguageFor(path) != Engine) throw new InvalidDataException($"{path} ({Engine.Extension})");
        string code = Code;
        await File.WriteAllTextAsync(path, code);
        SetDraft(new ScriptFile(Path.GetFileName(path), path), code);
        Output = string.Format(Language.scripting_saved, FileName);
        Refresh();
    }

    public async Task ExportReferenceAsync(string path)
    {
        if (!".md".Equals(Path.GetExtension(path), StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(path);
        await File.WriteAllTextAsync(path, ScriptApiDocGenerator.GenerateMarkdown());
        Output = string.Format(Language.scripting_generated, Path.GetFileName(path));
    }

    private void SetDraft(ScriptFile? file, string code)
    {
        _current = file;
        _saved = code;
        Code = code;
        this.RaisePropertyChanged(nameof(FileName));
        this.RaisePropertyChanged(nameof(SavePath));
    }
}
