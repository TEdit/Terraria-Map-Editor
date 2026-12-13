using System;
using System.IO;

namespace TEdit5.Services;

// This is the complete data contract. Never give the transport an exception object.
internal sealed record DiagnosticReport(string Category, string AppVersion, string OsFamily);

internal interface IDiagnosticTransport : IDisposable
{
    void TrackException(DiagnosticReport report);
}

internal sealed class DiagnosticReporting(Func<IDiagnosticTransport> factory) : IDisposable
{
    private readonly object _gate = new();
    private IDiagnosticTransport? _transport;
    private bool _disposed;
    private bool _reporting;

    internal void SetEnabled(bool enabled)
    {
        lock (_gate)
        {
            if (_disposed) return;
            if (!enabled)
            {
                ReleaseTransport();
                return;
            }

            if (_transport != null) return;
            try { _transport = factory(); }
            catch (Exception) { /* Leave reporting disabled if setup fails. */ }
        }
    }

    internal void ReportUnhandled(Exception ex)
    {
        // A revocation waits for any in-flight delivery. No pending messages or retries
        // survive it, and recursive failures in the transport cannot report themselves.
        lock (_gate)
        {
            if (_transport == null || _reporting || ex == null) return;
            _reporting = true;
            try
            {
                var category = ex switch
                {
                    UnauthorizedAccessException => "access",
                    IOException => "io",
                    ArgumentException => "argument",
                    InvalidOperationException => "state",
                    OutOfMemoryException => "memory",
                    TimeoutException => "timeout",
                    _ => "other"
                };
                var version = typeof(App).Assembly.GetName().Version?.ToString() ?? "0.0.0.0";
                var os = OperatingSystem.IsWindows() ? "windows" :
                    OperatingSystem.IsMacOS() ? "macos" :
                    OperatingSystem.IsLinux() ? "linux" : "other";
                _transport.TrackException(new DiagnosticReport(category, version, os));
            }
            catch (Exception) { /* Never obscure the original error or log transport details. */ }
            finally { _reporting = false; }
        }
    }

    private void ReleaseTransport()
    {
        var previous = _transport;
        _transport = null;
        try { previous?.Dispose(); }
        catch (Exception) { /* Revocation remains effective even if cleanup fails. */ }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            ReleaseTransport();
        }
    }
}
