using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using TEdit5.Services;

namespace TEdit5.Tests.Services;

public class ApplicationInsightsTransportTests
{
    // No inner handler or network. Each test injects this handler, even for invalid keys.
    private sealed class CaptureHandler(HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public bool Disposed { get; private set; }
        public Uri? Destination { get; private set; }
        public HttpMethod? Method { get; private set; }
        public Version? Protocol { get; private set; }
        public string[] Headers { get; private set; } = [];
        public string? ContentType { get; private set; }
        public byte[] Body { get; private set; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Destination = request.RequestUri;
            Method = request.Method;
            Protocol = request.Version;
            Headers = request.Headers.Select(header => header.Key).ToArray();
            ContentType = request.Content!.Headers.ContentType?.ToString();
            Body = await request.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            var response = new HttpResponseMessage(status);
            response.Headers.Location = new Uri("https://redirect.invalid/");
            return response;
        }

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }
    }

    [Test]
    public async Task OnlyApprovedFieldsAreSerializedInTheExceptionEnvelope()
    {
        using var activity = new Activity("private-operation").AddBaggage("private", "private-value").Start();
        var handler = new CaptureHandler();
        var key = Guid.NewGuid();
        using var transport = new ApplicationInsightsTransport(key, handler);
        transport.TrackException(new DiagnosticReport("io", "5.0.3.0", "linux"));

        await Assert.That(handler.Calls).IsEqualTo(1);
        await Assert.That(handler.Destination).IsEqualTo(new Uri("https://dc.services.visualstudio.com/v2/track"));
        await Assert.That(handler.Method).IsEqualTo(HttpMethod.Post);
        await Assert.That(handler.Protocol).IsEqualTo(HttpVersion.Version11);
        await Assert.That(handler.Headers).IsEmpty();
        await Assert.That(handler.ContentType).IsEqualTo("application/json");

        using var document = JsonDocument.Parse(handler.Body);
        var time = document.RootElement.GetProperty("time").GetDateTime();
        await Assert.That(time.Kind).IsEqualTo(DateTimeKind.Utc);
        var expected = JsonSerializer.SerializeToUtf8Bytes(new
        {
            name = "Microsoft.ApplicationInsights.Exception",
            time,
            iKey = key,
            data = new
            {
                baseType = "ExceptionData",
                baseData = new
                {
                    ver = 2,
                    exceptions = new[] { new { typeName = "Unhandled", message = "io", hasFullStack = false } },
                    properties = new { AppVersion = "5.0.3.0", OsFamily = "linux" }
                }
            }
        });
        await Assert.That(handler.Body.AsSpan().SequenceEqual(expected)).IsTrue();
    }

    [Test]
    [Arguments(HttpStatusCode.TemporaryRedirect)]
    [Arguments(HttpStatusCode.Unauthorized)]
    [Arguments(HttpStatusCode.TooManyRequests)]
    [Arguments(HttpStatusCode.ServiceUnavailable)]
    public async Task AttemptsOnceOnlyWhileEnabledAndReleasesHandlerOnRevocation(HttpStatusCode status)
    {
        var handler = new CaptureHandler(status);
        using var reporting = new DiagnosticReporting(() => new ApplicationInsightsTransport(Guid.NewGuid(), handler));
        var exception = new IOException("private-path", new Exception("private-inner"));
        exception.Data["private-key"] = "private-data";

        reporting.ReportUnhandled(exception);
        await Assert.That(handler.Calls).IsEqualTo(0);
        reporting.SetEnabled(true);
        reporting.ReportUnhandled(exception);
        await Assert.That(handler.Calls).IsEqualTo(1);
        await Assert.That(Encoding.UTF8.GetString(handler.Body)).DoesNotContain("private");
        reporting.SetEnabled(false);
        await Assert.That(handler.Disposed).IsTrue();
        reporting.ReportUnhandled(exception);
        await Assert.That(handler.Calls).IsEqualTo(1);
    }

    [Test]
    [Arguments("custom exception", "5.0", "windows")]
    [Arguments("io", "5.0+branch", "windows")]
    [Arguments("io", " 5.0", "windows")]
    [Arguments("io", "123456789.123456789.123456789.1", "windows")]
    [Arguments("io", "5.0", "custom-machine")]
    public async Task RejectsUnexpectedDataBeforeSending(string category, string version, string os)
    {
        var handler = new CaptureHandler();
        using var transport = new ApplicationInsightsTransport(Guid.NewGuid(), handler);
        transport.TrackException(new DiagnosticReport(category, version, os));
        await Assert.That(handler.Calls).IsEqualTo(0);
    }

    [Test]
    public async Task EmptyKeyIsRejected()
    {
        using var handler = new CaptureHandler();
        await Assert.That(() => new ApplicationInsightsTransport(Guid.Empty, handler)).ThrowsExactly<ArgumentException>();
        await Assert.That(handler.Calls).IsEqualTo(0);
    }
}
