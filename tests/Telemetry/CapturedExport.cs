using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using Azure.Core;
using Azure.Core.Pipeline;
using Azure.Monitor.OpenTelemetry.Exporter;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using Xunit;

namespace LedgerSudoku.Tests.Telemetry;

// Replaces only the network: the real exporter runs and this records the exact text it would send.
internal sealed class CapturedExport : HttpMessageHandler
{
    public const string ClientId = "33333333-3333-4333-8333-333333333333";

    private readonly StringBuilder _sent = new();

    // The exporter shares its sender between equal connection strings, so each test needs its own.
    public string ConnectionString { get; } =
        $"InstrumentationKey={Guid.NewGuid():D};IngestionEndpoint=https://ingest.invalid/";

    public void Attach(IServiceCollection services) =>
        services.PostConfigure<AzureMonitorExporterOptions>(options =>
        {
            options.Transport = new HttpClientTransport(this);
            options.Credential = new FakeCredential();
            options.DisableOfflineStorage = true;
            options.TracesPerSecond = null;
            options.SamplingRatio = 1.0F;
        });

    // A request ends in telemetry shortly after the client has its response, so wait for all of them.
    public async Task<string> FlushAsync(IServiceProvider services, int requests = 0)
    {
        for (int attempt = 0; ; attempt++)
        {
            string sent = Flush(services);
            if (Items(sent, "RequestData").Count >= requests)
            {
                return sent;
            }

            Assert.True(attempt < 100, $"Expected {requests} exported requests.");
            await Task.Delay(50);
        }
    }

    private string Flush(IServiceProvider services)
    {
        services.GetRequiredService<TracerProvider>().ForceFlush();
        services.GetRequiredService<LoggerProvider>().ForceFlush();
        services.GetService<MeterProvider>()?.ForceFlush();
        lock (_sent)
        {
            return _sent.ToString();
        }
    }

    // The exporter joins the pipeline when the host starts. The tests do not start the Functions
    // worker, because it would wait for a real Functions host.
    public static async Task StartExporterAsync(IServiceProvider services)
    {
        IHostedService registration = services.GetServices<IHostedService>()
            .Single(service => service.GetType().Name == "ExporterRegistrationHostedService");
        await registration.StartAsync(CancellationToken.None);
    }

    // One element per exported item, such as a request, a dependency, a message or an exception.
    public static List<JsonElement> Items(string sent, string baseType) => sent
        .Split('\n', StringSplitOptions.RemoveEmptyEntries)
        .Select(line => JsonDocument.Parse(line).RootElement)
        .Where(item => item.GetProperty("data").GetProperty("baseType").GetString() == baseType)
        .ToList();

    protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) =>
        SendAsync(request, cancellationToken).GetAwaiter().GetResult();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        await using Stream body = await request.Content!.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using Stream text = request.Content.Headers.ContentEncoding.Contains("gzip")
            ? new GZipStream(body, CompressionMode.Decompress)
            : body;
        using var reader = new StreamReader(text, Encoding.UTF8);
        string content = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        int items = content.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;
        lock (_sent)
        {
            _sent.Append(content).Append('\n');
        }

        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                $$"""{"itemsReceived":{{items}},"itemsAccepted":{{items}},"errors":[]}""", Encoding.UTF8, "application/json")
        };
    }

    private sealed class FakeCredential : TokenCredential
    {
        private static readonly AccessToken Token = new("fake", DateTimeOffset.MaxValue);

        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) => Token;

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            new(Token);
    }
}
