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

    [Fact]
    public void OnlyApprovedFieldsAreSerializedInTheExceptionEnvelope()
    {
        using var activity = new Activity("private-operation").AddBaggage("private", "private-value").Start();
        var handler = new CaptureHandler();
        var key = Guid.NewGuid();
        using var transport = new ApplicationInsightsTransport(key, handler);
        transport.TrackException(new DiagnosticReport("io", "5.0.3.0", "linux"));

        Assert.Equal(1, handler.Calls);
        Assert.Equal(new Uri("https://dc.services.visualstudio.com/v2/track"), handler.Destination);
        Assert.Equal(HttpMethod.Post, handler.Method);
        Assert.Equal(HttpVersion.Version11, handler.Protocol);
        Assert.Empty(handler.Headers);
        Assert.Equal("application/json", handler.ContentType);

        using var document = JsonDocument.Parse(handler.Body);
        var time = document.RootElement.GetProperty("time").GetDateTime();
        Assert.Equal(DateTimeKind.Utc, time.Kind);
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
        Assert.Equal(expected, handler.Body);
    }

    [Theory]
    [InlineData(HttpStatusCode.TemporaryRedirect)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public void AttemptsOnceOnlyWhileEnabledAndReleasesHandlerOnRevocation(HttpStatusCode status)
    {
        var handler = new CaptureHandler(status);
        using var reporting = new DiagnosticReporting(() => new ApplicationInsightsTransport(Guid.NewGuid(), handler));
        var exception = new IOException("private-path", new Exception("private-inner"));
        exception.Data["private-key"] = "private-data";

        reporting.ReportUnhandled(exception);
        Assert.Equal(0, handler.Calls);
        reporting.SetEnabled(true);
        reporting.ReportUnhandled(exception);
        Assert.Equal(1, handler.Calls);
        Assert.DoesNotContain("private", Encoding.UTF8.GetString(handler.Body));
        reporting.SetEnabled(false);
        Assert.True(handler.Disposed);
        reporting.ReportUnhandled(exception);
        Assert.Equal(1, handler.Calls);
    }

    [Theory]
    [InlineData("custom exception", "5.0", "windows")]
    [InlineData("io", "5.0+branch", "windows")]
    [InlineData("io", " 5.0", "windows")]
    [InlineData("io", "123456789.123456789.123456789.1", "windows")]
    [InlineData("io", "5.0", "custom-machine")]
    public void RejectsUnexpectedDataBeforeSending(string category, string version, string os)
    {
        var handler = new CaptureHandler();
        using var transport = new ApplicationInsightsTransport(Guid.NewGuid(), handler);
        transport.TrackException(new DiagnosticReport(category, version, os));
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public void EmptyKeyIsRejected()
    {
        using var handler = new CaptureHandler();
        Assert.Throws<ArgumentException>(() => new ApplicationInsightsTransport(Guid.Empty, handler));
        Assert.Equal(0, handler.Calls);
    }
}
