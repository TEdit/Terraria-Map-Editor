using TEdit.TexturePacks;
using TEdit5.Services;

namespace TEdit5.Tests.Services;

public class TextureDiagnosticsTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("tedit-texture-log-");

    public void Dispose() => _root.Delete(recursive: true);

    [Test]
    public async Task InvalidAssetsAreSummarizedWithoutIdentifyingDetails()
    {
        using var session = DesktopDiagnostics.StartForTests(_root.CreateSubdirectory("logs").FullName);
        var source = _root.CreateSubdirectory("private-content");
        File.WriteAllBytes(Path.Combine(source.CreateSubdirectory("Images").FullName, "Tiles_0.xnb"), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(source.FullName, "private-mod.tmod"), [1, 2, 3]);
        using var catalog = AppTextures.CreateCatalog(source.FullName, Path.Combine(_root.FullName, "cache"), [source.FullName]);
        await Task.WhenAll(catalog.Ready, catalog.ModsReady);
        for (int i = 0; i < 3; i++)
        {
            using var fallback = catalog.Open("Tiles_0");
            await Assert.That(fallback).IsNotNull();
        }
        var lines = File.ReadAllLines(DesktopDiagnostics.CurrentLog).Where(line => line.Contains("textures.")).ToArray();
        await Assert.That(lines.Length).IsEqualTo(4);
        var text = string.Join(Environment.NewLine, lines);
        text.ShouldContain("textures.start source=installed");
        text.ShouldContain("textures.cache.ready sheets=0 rebuilt=0 skipped=1 storage=empty");
        text.ShouldContain("textures.mods.ready archives=0 skipped=1");
        text.ShouldContain("textures.bundle.ready sheets=");
        text.ShouldNotContain("private-");
        text.ShouldNotContain("Tiles_0");
        text.ShouldNotContain(_root.Name);
    }

    [Test]
    public async Task LoadFailuresOnlyRecordTheSourceAndExceptionType()
    {
        using var session = DesktopDiagnostics.StartForTests(_root.CreateSubdirectory("logs").FullName);
        foreach (var source in Enum.GetValues<TextureSource>())
            AppTextures.ReportLoad(new(source), new IOException("private-details"));
        var log = File.ReadAllText(DesktopDiagnostics.CurrentLog);
        await Assert.That(log).DoesNotContain("private-details");
        foreach (var name in new[] { "bundle", "cache", "mods" })
            log.ShouldContain($"WARN textures.{name}.failed exception=IOException");
    }
}
