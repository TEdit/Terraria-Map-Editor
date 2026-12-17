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
        var versions = Expected.Value.Keys.Where(name => name.StartsWith("version "))
            .Select(name => int.Parse(name["version ".Length..])).ToArray();
        versions.ShouldContain(-38);
        versions.Length.ShouldBeGreaterThan(80);
        Check(folder => WorldSaveFingerprint.ForVersions(versions, folder));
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
                Expected.Value.ShouldContainKey(name);
                hash.ShouldBe(Expected.Value[name], name);
            }
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
