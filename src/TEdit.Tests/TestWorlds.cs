using System.IO;
using TEdit.Terraria.Tests;

[assembly: SkipWorldsOutsideCiSet]

namespace TEdit.Terraria.Tests;

/// <summary>
/// Chooses which Git LFS test worlds a run uses. By default every world runs. With
/// <c>TEDIT_TEST_WORLDS=ci</c> only the newest version world (<c>v*.wld.zip</c>) and
/// <c>CalamitySmall</c> run, so CI needs to download just those files from Git LFS.
/// </summary>
internal static class TestWorlds
{
    public const string Variable = "TEDIT_TEST_WORLDS";

    public static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "WorldFiles");

    public static bool CiOnly { get; } = string.Equals(
        Environment.GetEnvironmentVariable(Variable), "ci", StringComparison.OrdinalIgnoreCase);

    public static string SkipReason =>
        $"{Variable}=ci runs only {string.Join(" and ", CiSet)}; unset it to run every test world.";

    /// <summary>World names (such as <c>v1.4.5.5.wld</c>) that the CI subset keeps.</summary>
    public static IReadOnlyList<string> CiSet => _ciSet.Value;

    private static readonly Lazy<string[]> _ciSet = new(() =>
    {
        // Top level only, as in the CI workflows' Git LFS download filter.
        string? newest = Directory.Exists(Folder)
            ? Directory.EnumerateFiles(Folder, "v*.wld.zip", SearchOption.TopDirectoryOnly)
                .Select(path => Path.GetFileName(path))
                .Select(name => (Name: name, Version: VersionOf(name)))
                .Where(world => world.Version != null)
                .OrderBy(world => world.Version)
                .Select(world => world.Name)
                .LastOrDefault()
            : null;
        return newest == null
            ? ["CalamitySmall.wld"]
            : [newest[..^".zip".Length], "CalamitySmall.wld"];
    });

    /// <summary>Names of every world fixture that is kept in Git LFS.</summary>
    private static readonly Lazy<HashSet<string>> _fixtures = new(() => Archives()
        .Select(path => Path.GetFileName(path)[..^".zip".Length])
        .ToHashSet(StringComparer.OrdinalIgnoreCase));

    public static IEnumerable<string> Archives() => Directory.Exists(Folder)
        ? Directory.EnumerateFiles(Folder, "*.wld.zip", SearchOption.AllDirectories)
        : [];

    /// <summary>
    /// False when <paramref name="value"/> names a Git LFS world fixture (by file name, with or
    /// without folder, as <c>.wld</c>, <c>.wld.zip</c> or <c>.twld</c>) that this run leaves out.
    /// </summary>
    public static bool IsIncluded(string value)
    {
        if (!CiOnly) return true;
        string name = Path.GetFileName(value.Replace('\\', '/'));
        if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) name = name[..^".zip".Length];
        if (name.EndsWith(".twld", StringComparison.OrdinalIgnoreCase)) name = name[..^".twld".Length] + ".wld";
        if (!name.EndsWith(".wld", StringComparison.OrdinalIgnoreCase)) return true;
        if (!_fixtures.Value.Contains(name)) return true;
        return CiSet.Contains(name, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Skips the running test when it needs a world that this run leaves out.</summary>
    public static void Require(params string[] worlds) =>
        Skip.Unless(worlds.All(IsIncluded), SkipReason);

    private static Version? VersionOf(string archiveName)
    {
        // v1.4.5.5.wld.zip -> 1.4.5.5. Like the CI workflows, this skips names such as v1.2.0.3.1,
        // which have more parts than a Version holds.
        if (!archiveName.StartsWith('v')) return null;
        return Version.TryParse(archiveName[1..^".wld.zip".Length], out var version) ? version : null;
    }
}

/// <summary>Skips each test whose arguments name a world fixture that <see cref="TestWorlds"/> leaves out.</summary>
[AttributeUsage(AttributeTargets.Assembly)]
internal sealed class SkipWorldsOutsideCiSetAttribute() : SkipAttribute(TestWorlds.SkipReason)
{
    public override Task<bool> ShouldSkip(TestRegisteredContext context)
    {
        if (!TestWorlds.CiOnly) return Task.FromResult(false);
        var arguments = context.TestDetails.TestMethodArguments.Concat(context.TestDetails.TestClassArguments);
        return Task.FromResult(arguments.OfType<string>().Any(value => !TestWorlds.IsIncluded(value)));
    }
}
