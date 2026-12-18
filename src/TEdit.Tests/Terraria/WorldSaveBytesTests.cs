using System.IO;
using Shouldly;

namespace TEdit.Terraria.Tests;

public class WorldSaveBytesTests
{
    private static readonly string Fixtures = Path.Combine(AppContext.BaseDirectory, "WorldFiles");
    private static readonly Lazy<Dictionary<string, string>> Expected = new(() =>
        File.ReadLines(Path.Combine(AppContext.BaseDirectory, "WorldSaveFingerprints.txt"))
            .Select(line => line.Split('\t')).ToDictionary(parts => parts[0], parts => parts[1]));

    public static IEnumerable<string> Worlds() => FindWorlds(Fixtures);

    internal static IEnumerable<string> FindWorlds(string folder) =>
        Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Where(path => Path.GetExtension(path) is ".wld" or ".world")
            .Select(path => Path.GetRelativePath(folder, path))
            .Order(StringComparer.Ordinal);

    [Test]
    [MethodDataSource(nameof(Worlds))]
    public void WorldFile_IsWrittenWithTheSameBytes(string world) =>
        Check(folder => WorldSaveFingerprint.ForWorld(Path.Combine(Fixtures, world), folder));

    [Test]
    public void EveryVersion_IsWrittenWithTheSameBytes()
    {
        // Every version that TEdit offers, and both sides of each point where the writers change.
        int[] boundaries = [-38, 25, 26, 28, 33, 41, 42, 43, 48, 49, 51, 87, 222, 223, 268];
        var versions = WorldConfiguration.SaveConfiguration.SaveVersions.Select(data => data.SaveVersion)
            .Concat(boundaries).Distinct().Order().ToArray();
        Check(folder => WorldSaveFingerprint.ForVersions(versions, folder));
    }

    [Test]
    public void EverySavedHashIsChecked()
    {
        Skip.When(TestWorlds.CiOnly, TestWorlds.SkipReason);
        var worlds = Worlds().Select(path => Path.GetFileName(path)).ToArray();
        Expected.Value.Keys
            .Where(name => !name.StartsWith("version ") && !name.StartsWith("schematic ") && name != "undo")
            .ShouldBe(worlds.Concat(worlds.Select(name => name + " edited")), ignoreOrder: true);
    }

    [Test]
    public void SchematicsAndUndo_AreWrittenWithTheSameBytes() => Check(WorldSaveFingerprint.ForSchematicsAndUndo);

    private static void Check(Func<string, IEnumerable<(string Name, string Hash)>> save)
    {
        var folder = Directory.CreateTempSubdirectory("tedit-bytes-").FullName;
        try
        {
            foreach (var (name, hash) in save(folder))
            {
                Expected.Value.ShouldContainKey(name, $"WorldSaveFingerprints.txt has no hash for it. It is now {hash}.");
                hash.ShouldBe(Expected.Value[name], name);
            }
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
