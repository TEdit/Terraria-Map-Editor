using TUnit.Assertions.Enums;
using System.Text.Json;
using TEdit5.Services;

namespace TEdit5.Tests.Services;

public class DiagnosticReportingTests
{
    private sealed class LocalTransport : IDiagnosticTransport
    {
        public List<DiagnosticReport> Reports { get; } = [];
        public int Disposals { get; private set; }
        public Action? Tracking { get; init; }
        public Action? Disposing { get; init; }

        public void TrackException(DiagnosticReport report)
        {
            Reports.Add(report);
            Tracking?.Invoke();
        }

        public void Dispose()
        {
            Disposals++;
            Disposing?.Invoke();
        }
    }

    [Test]
    public async Task DisabledByDefaultAndRevocationDoesNotKeepOrReplayErrors()
    {
        var created = new List<LocalTransport>();
        using var reporting = new DiagnosticReporting(() =>
        {
            var local = new LocalTransport();
            created.Add(local);
            return local;
        });

        reporting.ReportUnhandled(new Exception());
        reporting.SetEnabled(false);
        await Assert.That(created).IsEmpty();

        reporting.SetEnabled(true);
        reporting.SetEnabled(true);
        var first = created.ShouldHaveSingleItem();
        await Assert.That(first.Reports).IsEmpty();
        reporting.ReportUnhandled(new IOException());
        reporting.SetEnabled(false);
        reporting.SetEnabled(false);
        reporting.ReportUnhandled(new ArgumentException());
        await Assert.That(first.Reports.ShouldHaveSingleItem().Category).IsEqualTo("io");
        await Assert.That(first.Disposals).IsEqualTo(1);

        reporting.SetEnabled(true);
        await Assert.That(created.Count).IsEqualTo(2);
        await Assert.That(created[1].Reports).IsEmpty();
        reporting.ReportUnhandled(new TimeoutException());
        reporting.Dispose();
        reporting.Dispose();
        reporting.SetEnabled(true);
        reporting.ReportUnhandled(new Exception());
        await Assert.That(created.Count).IsEqualTo(2);
        await Assert.That(created[1].Disposals).IsEqualTo(1);
        await Assert.That(created[1].Reports.ShouldHaveSingleItem().Category).IsEqualTo("timeout");
    }

    private sealed class PrivateException() : Exception("private message", new IOException("private inner message"))
    {
        public int Reads { get; private set; }
        public override string Message { get { Reads++; return base.Message; } }
        public override string? StackTrace { get { Reads++; return "private stack"; } }
        public override string ToString() { Reads++; return "private details"; }
    }

    [Test]
    public async Task OnlyFixedCategoryNumericVersionAndOperatingSystemFamilyReachTheTransport()
    {
        var local = new LocalTransport();
        using var reporting = new DiagnosticReporting(() => local);
        reporting.SetEnabled(true);
        var error = new PrivateException { Source = "private source", HelpLink = "private link" };
        error.Data["user"] = "private data";
        reporting.ReportUnhandled(error);

        await Assert.That(error.Reads).IsEqualTo(0);
        var report = local.Reports.ShouldHaveSingleItem();
        var payload = JsonSerializer.SerializeToElement(report);
        await Assert.That(payload.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToArray()).IsEquivalentTo(new[] { "AppVersion", "Category", "OsFamily" }, CollectionOrdering.Matching);
        await Assert.That(report.Category).IsEqualTo("other");
        await Assert.That(report.AppVersion).Matches(@"^[0-9]+(?:\.[0-9]+){1,3}$");
        await Assert.That(report.AppVersion).IsEqualTo(typeof(App).Assembly.GetName().Version!.ToString());
        await Assert.That(new[] { "windows", "macos", "linux", "other" }).Contains(report.OsFamily);
    }

    [Test]
    public async Task SetupDeliveryAndDisposalFailuresDoNotEscapeOrTriggerRetries()
    {
        int attempts = 0;
        var local = new LocalTransport
        {
            Tracking = () => throw new IOException(),
            Disposing = () => throw new InvalidOperationException()
        };
        using var reporting = new DiagnosticReporting(() =>
            ++attempts == 1 ? throw new InvalidOperationException() : local);
        reporting.SetEnabled(true);
        reporting.ReportUnhandled(new Exception());
        await Assert.That(local.Reports).IsEmpty();
        await Assert.That(attempts).IsEqualTo(1);
        reporting.SetEnabled(true);
        reporting.ReportUnhandled(new ArgumentNullException());
        reporting.SetEnabled(false);
        reporting.ReportUnhandled(new Exception());
        await Assert.That(attempts).IsEqualTo(2);
        await Assert.That(local.Disposals).IsEqualTo(1);
        await Assert.That(local.Reports.ShouldHaveSingleItem().Category).IsEqualTo("argument");
    }

    [Test]
    public async Task RecursiveErrorsInTheTransportAreIgnored()
    {
        DiagnosticReporting? active = null;
        var local = new LocalTransport { Tracking = () => active!.ReportUnhandled(new Exception()) };
        using var reporting = new DiagnosticReporting(() => local);
        active = reporting;
        reporting.SetEnabled(true);
        reporting.ReportUnhandled(new InvalidOperationException());
        await Assert.That(local.Reports.ShouldHaveSingleItem().Category).IsEqualTo("state");
    }

    [Test]
    public async Task RevocationWaitsForDeliveryAndPreventsSubsequentReports()
    {
        // Use dedicated workers so neither half of the lock test waits for a free
        // thread-pool slot while the rest of the desktop suite is running.
        using var release = new ManualResetEventSlim();
        using var entered = new ManualResetEventSlim();
        using var revoking = new ManualResetEventSlim();
        var timeout = TimeSpan.FromSeconds(5);
        bool finished = false;
        bool? disposedAfterDelivery = null;
        var local = new LocalTransport
        {
            Tracking = () =>
            {
                entered.Set();
                finished = release.Wait(timeout * 3);
            },
            Disposing = () => disposedAfterDelivery = finished
        };
        using var reporting = new DiagnosticReporting(() => local);
        reporting.SetEnabled(true);
        var delivery = new Thread(() => reporting.ReportUnhandled(new UnauthorizedAccessException()));
        var disable = new Thread(() =>
        {
            revoking.Set();
            reporting.SetEnabled(false);
        });
        delivery.Start();
        try
        {
            await Assert.That(entered.Wait(timeout)).IsTrue();
            disable.Start();
            await Assert.That(revoking.Wait(timeout)).IsTrue();
            await Assert.That(disable.IsAlive).IsTrue();
        }
        finally
        {
            release.Set();
            await Assert.That(delivery.Join(timeout)).IsTrue();
            if (disable.IsAlive) await Assert.That(disable.Join(timeout)).IsTrue();
        }
        reporting.ReportUnhandled(new Exception());
        await Assert.That(disposedAfterDelivery).IsTrue();
        await Assert.That(local.Reports.ShouldHaveSingleItem().Category).IsEqualTo("access");
        await Assert.That(local.Disposals).IsEqualTo(1);
    }
}
