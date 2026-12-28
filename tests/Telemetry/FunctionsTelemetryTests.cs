// Both apps have a public Program class, so this assembly has its own name.
extern alias functions;

using LedgerSudoku.Core.Data;
using LedgerSudoku.Core.Entities;
using LedgerSudoku.Core.Telemetry;
using LedgerSudoku.Tests.Fixtures;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenTelemetry.Trace;
using Xunit;
using Xunit.Abstractions;
using ProcessGameResultFunction = functions::LedgerSudoku.Functions.Daily.ProcessGameResultFunction;
using TelemetryExtensions = functions::LedgerSudoku.Functions.Hosting.TelemetryExtensions;

namespace LedgerSudoku.Tests.Telemetry;

[Collection(LocalDbCollection.Name)]
public sealed class FunctionsTelemetryTests(LocalDbFixture fixture, ITestOutputHelper output)
{
    [Fact]
    public async Task FailedSave_ExportsTheErrorNumberButNotTheUser()
    {
        string oid = $"user-{Guid.NewGuid():N}";
        var export = new CapturedExport();
        using IHost host = Build(export);
        await CapturedExport.StartExporterAsync(host.Services);
        var tracer = host.Services.GetRequiredService<TracerProvider>().GetTracer("Azure.Test");
        ILogger logger = host.Services.GetRequiredService<ILogger<ProcessGameResultFunction>>();

        using (tracer.StartActiveSpan("ProcessGameResult"))
        {
            await using AsyncServiceScope scope = host.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await InsertUserAsync(db, oid);
            db.ChangeTracker.Clear();

            var failure = await Assert.ThrowsAsync<RedactedException>(
                () => TelemetryExtensions.RedactFailureAsync(() => InsertUserAsync(db, oid)));
            Assert.DoesNotContain(oid, failure.ToString());
            Assert.Contains("(SQL error 2627)", failure.Message);
            Assert.Contains(nameof(InsertUserAsync), failure.StackTrace);
            logger.LogError(failure, "Processed game result message: Outcome={Outcome}", "Failed");
        }

        string sent = await export.FlushAsync(host.Services);
        output.WriteLine(sent);
        Assert.DoesNotContain(oid, sent, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Quentin Player", sent, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("(SQL error 2627)", sent);
        Assert.Contains("INSERT INTO [Users]", sent);
        Assert.Contains("Processed game result message", sent);
        Assert.Single(CapturedExport.Items(sent, "RemoteDependencyData")
            .Select(item => item.GetProperty("tags").GetProperty("ai.operation.id").GetString())
            .Distinct());
    }

    [Theory]
    [InlineData("Microsoft.Azure.Functions.Worker.Logging.WorkerLoggerProvider")]
    [InlineData("Microsoft.Extensions.Logging.Console.ConsoleLoggerProvider")]
    public void LibraryLogs_AreNotSentToTheHost(string provider)
    {
        using IHost host = Build(new CapturedExport());
        LoggerFilterRule rule = Assert.Single(
            host.Services.GetRequiredService<IOptions<LoggerFilterOptions>>().Value.Rules,
            rule => rule.ProviderName == provider);

        Assert.False(rule.Filter!(provider, "Microsoft.EntityFrameworkCore.Update", LogLevel.Error));
        Assert.True(rule.Filter(provider, typeof(ProcessGameResultFunction).FullName, LogLevel.Information));
    }

    // The rule above names an internal type. This fails if a package update renames it.
    [Fact]
    public void HostLogProvider_StillHasTheExpectedName()
    {
        using IHost host = Build(new CapturedExport());

        Assert.Contains(
            host.Services.GetServices<ILoggerProvider>(),
            provider => provider.GetType().FullName == "Microsoft.Azure.Functions.Worker.Logging.WorkerLoggerProvider");
    }

    [Fact]
    public void WithoutConnectionString_NothingIsRegistered()
    {
        FunctionsApplicationBuilder builder = CreateBuilder(connectionString: null, clientId: null);
        int before = builder.Services.Count;

        TelemetryExtensions.AddLedgerTelemetry(builder);

        Assert.Equal(before, builder.Services.Count);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-guid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public void WithoutValidClientId_FailsAndNamesTheSetting(string? clientId)
    {
        var export = new CapturedExport();
        FunctionsApplicationBuilder builder = CreateBuilder(export.ConnectionString, clientId);

        var error = Assert.Throws<InvalidOperationException>(() => TelemetryExtensions.AddLedgerTelemetry(builder));

        Assert.Contains(TelemetrySettings.ClientIdKey, error.Message);
        Assert.DoesNotContain(export.ConnectionString, error.Message);
    }

    [Fact]
    public async Task CancelledFunction_KeepsItsExceptionType() =>
        await Assert.ThrowsAsync<TaskCanceledException>(
            () => TelemetryExtensions.RedactFailureAsync(() => Task.FromException(new TaskCanceledException())));

    private IHost Build(CapturedExport export)
    {
        FunctionsApplicationBuilder builder = CreateBuilder(export.ConnectionString, CapturedExport.ClientId);
        builder.Services.AddDbContext<AppDbContext>(options => options.UseLedgerSqlServer(fixture.ConnectionString));
        TelemetryExtensions.AddLedgerTelemetry(builder);
        export.Attach(builder.Services);
        return builder.Build();
    }

    private static FunctionsApplicationBuilder CreateBuilder(string? connectionString, string? clientId)
    {
        FunctionsApplicationBuilder builder = FunctionsApplication.CreateBuilder([]);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            // Only read when the worker is created; no test connects to it.
            ["Functions:Worker:HostEndpoint"] = "http://127.0.0.1:1",
            [TelemetrySettings.ConnectionStringKey] = connectionString,
            [TelemetrySettings.ClientIdKey] = clientId
        });
        return builder;
    }

    private static async Task InsertUserAsync(AppDbContext db, string oid)
    {
        db.Users.Add(new User
        {
            Oid = oid,
            DisplayName = "Quentin Player",
            CreatedAtUtc = DateTime.UtcNow,
            LastSeenAtUtc = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
    }
}
