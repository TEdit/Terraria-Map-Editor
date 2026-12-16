using System.IO.Compression;
using System.Runtime.InteropServices;
using TEdit.Services;
using TEdit5.Services;
using TEdit5.ViewModels;

namespace TEdit5.Tests.Services;

public class DesktopDiagnosticsTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("tedit-diagnostics-");

    public void Dispose() => _root.Delete(recursive: true);

    [Test]
    [Arguments(0)]
    [Arguments(3)] // Handled Wayland startup failure
    public async Task LiveSessionExportsSafeFactsAndExitsWithoutACrashPrompt(int exitCode)
    {
        string path;
        using (DesktopDiagnostics.StartForTests(_root.FullName, exitCode))
        {
            path = DesktopDiagnostics.CurrentLog;
            DesktopDiagnostics.Info("graphics.start", "renderer=desktopgl backend=auto");
            DesktopDiagnostics.Warn("world.open.failed", new IOException($"private-message {_root.FullName}"));
            DesktopDiagnostics.Info("private-message\nheader");
            DesktopDiagnostics.Info("world.open", "source=C:\\private-file");
            DesktopDiagnostics.Info("world.save", "status=ok\npassword=private-value");
            DesktopDiagnostics.Info("update.check", "token=private-value");
            string log = File.ReadAllText(path);
            log.ShouldContain($"INFO desktop.start version={MainWindowViewModel.DisplayVersion}");
            log.ShouldContain($"architecture={RuntimeInformation.ProcessArchitecture} dotnet={Environment.Version}");
            log.ShouldContain("INFO graphics.start renderer=desktopgl backend=auto");
            log.ShouldContain("WARN world.open.failed exception=IOException");
            log.ShouldNotContain("private-");
            log.ShouldNotContain(_root.Name);
            CrashReportSession.FindPrevious(_root.FullName).ShouldBeNull();

            File.WriteAllText(Path.Combine(_root.FullName, "TEdit_unrelated.0.txt"), "private-data");
            var destination = Path.Combine(_root.FullName, "report.zip");
            await Task.Run(() => DesktopDiagnostics.SaveCurrent(destination));
            using var zip = ZipFile.OpenRead(destination);
            zip.Entries.Count.ShouldBe(2);
            using var live = new StreamReader(zip.GetEntry(Path.GetFileName(path))!.Open());
            live.ReadToEnd().ShouldBe(log);
            using var report = new StreamReader(zip.GetEntry("report.txt")!.Open());
            report.ReadToEnd().ShouldContain($"TEdit {MainWindowViewModel.DisplayVersion}");
        }
        File.ReadAllText(path).ShouldContain($"desktop.shutdown exit={exitCode}");
        CrashReportSession.FindPrevious(_root.FullName).ShouldBeNull();
        _root.GetFiles("*.pending").ShouldBeEmpty();
    }

    [Test]
    public async Task BackgroundWritesStayInTheirOwnSessionAndStopOnExit()
    {
        var signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task late;
        string path;
        using (DesktopDiagnostics.StartForTests(_root.FullName))
        {
            path = DesktopDiagnostics.CurrentLog;
            late = Task.Run(async () =>
            {
                await signal.Task;
                DesktopDiagnostics.Info("late.callback");
            });
            await Task.WhenAll(Enumerable.Range(0, 64).Select(i => Task.Run(() =>
                DesktopDiagnostics.Info("test.concurrent", $"count={i}"))));
            using (DesktopDiagnostics.StartForTests(_root.CreateSubdirectory("nested").FullName))
            {
                DesktopDiagnostics.Warn("nested.failed");
                File.ReadAllText(DesktopDiagnostics.CurrentLog).ShouldContain("nested.failed");
            }
            DesktopDiagnostics.CurrentLog.ShouldBe(path);
            for (int i = 0; i < 20; i++) DesktopDiagnostics.Warn("repeated.warning");
        }
        signal.SetResult();
        await late;
        string[] lines = File.ReadAllLines(path);
        lines.Where(l => l.Contains("repeated.warning")).ShouldHaveSingleItem();
        lines.Where(l => l.Contains("nested.failed") || l.Contains("late.callback")).ShouldBeEmpty();
        lines.Where(l => l.Contains("test.concurrent")).Select(l => l.Split("count=")[1])
            .Order().ShouldBe(Enumerable.Range(0, 64).Select(i => i.ToString()).Order());
    }

    [Test]
    public void CleanupOnlyRemovesOldCompletedLogsInPlainDirectories()
    {
        string OldFile(string name)
        {
            var path = Path.Combine(_root.FullName, name);
            File.WriteAllText(path, "previous");
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-8));
            return path;
        }
        var completed = OldFile($"TEdit_20240101_010203_{Guid.NewGuid():N}.2.txt");
        var pending = $"TEdit_20240101_010204_{Guid.NewGuid():N}";
        var crash = OldFile(pending + ".0.txt");
        var marker = OldFile(pending + ".pending");
        var other = OldFile("TEdit_unrelated.0.txt");
        var recent = Path.Combine(_root.FullName, $"TEdit_20240101_010205_{Guid.NewGuid():N}.0.txt");
        File.WriteAllText(recent, "recent");
        using var session = DesktopDiagnostics.StartForTests(_root.FullName);
        // macOS temporary directories can have a linked /var ancestor.
        File.Exists(completed).ShouldBe(!WorldCache.IsPlainDirectory(_root.FullName));
        foreach (var path in new[] { crash, marker, other, recent }) File.Exists(path).ShouldBeTrue();
    }

    [Test]
    public void RotationKeepsAtMostThreeFilesAndUnavailableStorageDoesNotThrow()
    {
        var invalid = Path.Combine(_root.FullName, "file");
        File.WriteAllText(invalid, "existing");
        using (DesktopDiagnostics.StartForTests(invalid)) DesktopDiagnostics.Warn("disk.unavailable");
        File.ReadAllText(invalid).ShouldBe("existing");

        using var session = DesktopDiagnostics.StartForTests(_root.FullName);
        var path = DesktopDiagnostics.CurrentLog;
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            DesktopDiagnostics.Warn("disk.locked");
        for (var i = 0; i < 4; i++)
        {
            using (var output = File.OpenWrite(path)) output.SetLength(2 * 1024 * 1024);
            DesktopDiagnostics.Info("test.rotate", $"count={i}");
        }
        File.ReadAllText(path).ShouldContain("test.rotate count=3");
        var files = _root.GetFiles("*.txt");
        files.Length.ShouldBe(3);
        files.All(file => file.Length <= 2 * 1024 * 1024).ShouldBeTrue();
    }
}
