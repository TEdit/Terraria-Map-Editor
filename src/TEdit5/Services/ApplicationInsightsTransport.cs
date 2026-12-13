using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace TEdit5.Services;

/// <summary>Single-attempt exception delivery for a deployment that explicitly configures it.</summary>
internal sealed class ApplicationInsightsTransport : IDiagnosticTransport
{
    private static readonly Uri Ingestion = new("https://dc.services.visualstudio.com/v2/track");
    private readonly Guid _key;
    private readonly HttpClient _client;

    internal ApplicationInsightsTransport(Guid key, HttpMessageHandler? handler = null)
    {
        if (key == Guid.Empty) throw new ArgumentException(nameof(key));
        _key = key;
        _client = new HttpClient(handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseProxy = false,
            Credentials = null,
            PreAuthenticate = false,
            ActivityHeadersPropagator = null,
            ConnectTimeout = TimeSpan.FromSeconds(1),
            MaxResponseHeadersLength = 8,
            MaxResponseDrainSize = 0,
            MaxConnectionsPerServer = 1
        })
        {
            Timeout = TimeSpan.FromSeconds(2)
        };
    }

    public void TrackException(DiagnosticReport report)
    {
        // Validate the boundary independently of the caller. Never serialize an entire
        // record, since adding a property to it must not silently change the wire format.
        if (report is not
            {
                Category: "access" or "io" or "argument" or "state" or "memory" or "timeout" or "other",
                OsFamily: "windows" or "macos" or "linux" or "other",
                AppVersion.Length: <= 23
            } || !Version.TryParse(report.AppVersion, out var version) || version.ToString() != report.AppVersion)
            return;

        var body = JsonSerializer.SerializeToUtf8Bytes(new
        {
            name = "Microsoft.ApplicationInsights.Exception",
            time = DateTime.UtcNow,
            iKey = _key,
            data = new
            {
                baseType = "ExceptionData",
                baseData = new
                {
                    ver = 2,
                    // The schema requires a message. Only the approved category is used.
                    exceptions = new[] { new { typeName = "Unhandled", message = report.Category, hasFullStack = false } },
                    properties = new { report.AppVersion, report.OsFamily }
                }
            }
        });

        using var request = new HttpRequestMessage(HttpMethod.Post, Ingestion)
        {
            Version = HttpVersion.Version11,
            VersionPolicy = HttpVersionPolicy.RequestVersionExact,
            Content = new ByteArrayContent(body)
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        // No response body, retry, redirect or queue. DiagnosticReporting owns the
        // failure boundary and serializes this attempt with consent revocation.
        using var response = _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead)
            .GetAwaiter().GetResult();
    }

    public void Dispose() => _client.Dispose();
}
