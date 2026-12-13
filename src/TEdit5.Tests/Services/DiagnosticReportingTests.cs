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

    [Fact]
    public void DisabledByDefaultAndRevocationDoesNotKeepOrReplayErrors()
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
        Assert.Empty(created);

        reporting.SetEnabled(true);
        reporting.SetEnabled(true);
        var first = Assert.Single(created);
        Assert.Empty(first.Reports);
        reporting.ReportUnhandled(new IOException());
        reporting.SetEnabled(false);
        reporting.SetEnabled(false);
        reporting.ReportUnhandled(new ArgumentException());
        Assert.Equal("io", Assert.Single(first.Reports).Category);
        Assert.Equal(1, first.Disposals);

        reporting.SetEnabled(true);
        Assert.Equal(2, created.Count);
        Assert.Empty(created[1].Reports);
        reporting.ReportUnhandled(new TimeoutException());
        reporting.Dispose();
        reporting.Dispose();
        reporting.SetEnabled(true);
        reporting.ReportUnhandled(new Exception());
        Assert.Equal(2, created.Count);
        Assert.Equal(1, created[1].Disposals);
        Assert.Equal("timeout", Assert.Single(created[1].Reports).Category);
    }

    private sealed class PrivateException() : Exception("private message", new IOException("private inner message"))
    {
        public int Reads { get; private set; }
        public override string Message { get { Reads++; return base.Message; } }
        public override string? StackTrace { get { Reads++; return "private stack"; } }
        public override string ToString() { Reads++; return "private details"; }
    }

    [Fact]
    public void OnlyFixedCategoryNumericVersionAndOperatingSystemFamilyReachTheTransport()
    {
        var local = new LocalTransport();
        using var reporting = new DiagnosticReporting(() => local);
        reporting.SetEnabled(true);
        var error = new PrivateException { Source = "private source", HelpLink = "private link" };
        error.Data["user"] = "private data";
        reporting.ReportUnhandled(error);

        Assert.Equal(0, error.Reads);
        var report = Assert.Single(local.Reports);
        var payload = JsonSerializer.SerializeToElement(report);
        Assert.Equal(new[] { "AppVersion", "Category", "OsFamily" },
            payload.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal("other", report.Category);
        Assert.Matches(@"^[0-9]+(?:\.[0-9]+){1,3}$", report.AppVersion);
        Assert.Equal(typeof(App).Assembly.GetName().Version!.ToString(), report.AppVersion);
        Assert.Contains(report.OsFamily, new[] { "windows", "macos", "linux", "other" });
    }

    [Fact]
    public void SetupDeliveryAndDisposalFailuresDoNotEscapeOrTriggerRetries()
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
        Assert.Empty(local.Reports);
        Assert.Equal(1, attempts);
        reporting.SetEnabled(true);
        reporting.ReportUnhandled(new ArgumentNullException());
        reporting.SetEnabled(false);
        reporting.ReportUnhandled(new Exception());
        Assert.Equal(2, attempts);
        Assert.Equal(1, local.Disposals);
        Assert.Equal("argument", Assert.Single(local.Reports).Category);
    }

    [Fact]
    public void RecursiveErrorsInTheTransportAreIgnored()
    {
        DiagnosticReporting? active = null;
        var local = new LocalTransport { Tracking = () => active!.ReportUnhandled(new Exception()) };
        using var reporting = new DiagnosticReporting(() => local);
        active = reporting;
        reporting.SetEnabled(true);
        reporting.ReportUnhandled(new InvalidOperationException());
        Assert.Equal("state", Assert.Single(local.Reports).Category);
    }

    [Fact]
    public void RevocationWaitsForDeliveryAndPreventsSubsequentReports()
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
            Assert.True(entered.Wait(timeout));
            disable.Start();
            Assert.True(revoking.Wait(timeout));
            Assert.True(disable.IsAlive);
        }
        finally
        {
            release.Set();
            Assert.True(delivery.Join(timeout));
            if (disable.IsAlive) Assert.True(disable.Join(timeout));
        }
        reporting.ReportUnhandled(new Exception());
        Assert.True(disposedAfterDelivery);
        Assert.Equal("access", Assert.Single(local.Reports).Category);
        Assert.Equal(1, local.Disposals);
    }
}
