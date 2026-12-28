using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerSudoku.Api.Messaging;
using LedgerSudoku.Core.Daily;
using LedgerSudoku.Core.Data;
using LedgerSudoku.Core.Entities;
using LedgerSudoku.Core.Telemetry;
using LedgerSudoku.Core.Users;
using LedgerSudoku.Tests.Auth;
using LedgerSudoku.Tests.Data;
using LedgerSudoku.Tests.Fixtures;
using LedgerSudoku.Tests.PuzzleBank;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Console;
using OpenTelemetry.Trace;
using Xunit;
using Xunit.Abstractions;

namespace LedgerSudoku.Tests.Telemetry;

[Collection(LocalDbCollection.Name)]
public sealed class ApiTelemetryTests(LocalDbFixture fixture, ITestOutputHelper output)
{
    private const string Clues =
        "070015004000009010004362900300500271000000000200000300007106000013040096600050000";

    private const string Solution =
        "972815634836479512154362987369584271781623459245791368497136825513248796628957143";

    private const string PlayerName = "Zebulon Quux";
    private const string Email = "zebulon@example.com";
    private const string UrlSecret = "secret-in-the-address";
    private static readonly string HmacKey = Convert.ToBase64String(Enumerable.Range(101, 48).Select(i => (byte)i).ToArray());

    [Fact]
    public async Task RealRequests_ExportNoPersonalDataOrSecrets()
    {
        var date = new DateOnly(2048, 3, 1);
        string oid = Guid.NewGuid().ToString("D");
        DailyPuzzle puzzle = await SeedPuzzleAsync(date);
        var export = new CapturedExport();
        var console = new ConcurrentQueue<string>();
        var mode = new Faults();
        using var tenant = new FakeEntraTenant();
        await using var root = tenant.CreateApi(fixture.ConnectionString, useTokenName: "true");
        await using var api = WithTelemetry(root, export, console, services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(new TestTimeProvider(new DateTimeOffset(date, new TimeOnly(9, 0), TimeSpan.Zero)));
            services.RemoveAll<IResultPublisher>();
            services.AddSingleton<IResultPublisher, NoPublisher>();
            services.ConfigureDbContext<AppDbContext>(options =>
                options.AddInterceptors(new SqlCommandHook(sql => mode.BeforeAsync(sql, fixture, puzzle.Id, oid))));
        });
        using HttpClient client = api.CreateClient();
        string accessToken = tenant.Token(("oid", oid), ("name", PlayerName), ("preferred_username", Email));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        // The hook stores the attempt first, so this insert fails with the user id in the SQL error.
        mode.DuplicateAttempt = true;
        using HttpResponseMessage start = await client.PostAsync("/api/daily/start", content: null);
        Assert.Equal(HttpStatusCode.OK, start.StatusCode);
        Assert.False(mode.DuplicateAttempt);
        string dailyToken = (await start.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;

        Guid gameId = Guid.NewGuid();
        object body = new { gameId, dailyPuzzleId = puzzle.Id, token = dailyToken, submittedGrid = Solution, clientSeconds = 60 };
        using HttpResponseMessage submit = await client.PostAsJsonAsync("/api/daily/submit", body);
        Assert.Equal(HttpStatusCode.Accepted, submit.StatusCode);
        Assert.Equal(HttpStatusCode.OK, await StatusOfAsync(client, $"/api/daily/status/{gameId}"));
        Assert.Equal(HttpStatusCode.OK, await StatusOfAsync(client, "/api/me"));
        Assert.Equal(HttpStatusCode.OK, await StatusOfAsync(client, $"/api/leaderboard?date=2048-03-01&access_token={UrlSecret}"));

        mode.FailWith = $"Cannot open {oid} for {PlayerName} with {HmacKey}";
        try
        {
            using HttpResponseMessage failed = await client.GetAsync("/api/games");
            Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        }
        catch (InvalidOperationException)
        {
            // The test server passes unhandled exceptions to the client.
        }

        mode.FailWith = null;
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", tenant.Token(("oid", oid), ("aud", "another-api"), ("name", PlayerName)));
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusOfAsync(client, "/api/me"));

        string sent = await export.FlushAsync(api.Services, requests: 7);
        output.WriteLine(sent);

        string consoleText = string.Join('\n', console);
        foreach (string text in new[] { sent, consoleText })
        {
            foreach (string secret in new[]
            {
                oid, oid.Replace("-", ""), PlayerName, "Zebulon", Email, HmacKey, UrlSecret, Solution, Clues,
                accessToken, accessToken.Split('.')[1], accessToken.Split('.')[2], dailyToken, dailyToken.Split('.')[^1]
            })
            {
                Assert.DoesNotContain(secret, text, StringComparison.OrdinalIgnoreCase);
            }
        }

        // Without these the checks above could pass because nothing was exported.
        Assert.Contains(CapturedExport.Items(sent, "RequestData"), item => Name(item).Contains("/api/daily/submit"));
        Assert.Contains(CapturedExport.Items(sent, "RemoteDependencyData"), item => item.ToString().Contains("[DailyAttempts]"));
        Assert.Contains(CapturedExport.Items(sent, "ExceptionData"), item => item.ToString().Contains("(SQL error 2627)"));
        Assert.DoesNotContain("db.query.parameter", sent, StringComparison.Ordinal);
        Assert.DoesNotContain("Violation of PRIMARY KEY", sent, StringComparison.Ordinal);
        Assert.Contains("Violation of PRIMARY KEY", mode.SeenError, StringComparison.Ordinal);
        Assert.Contains(oid, mode.SeenError, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SqlCalls_BelongToTheTraceOfTheirRequest()
    {
        var export = new CapturedExport();
        await using var api = WithTelemetry(fixture.Factory, export);
        using HttpClient client = api.CreateClient();

        Assert.Equal(HttpStatusCode.NotFound, await StatusOfAsync(client, "/api/leaderboard?date=2001-01-01"));

        string sent = await export.FlushAsync(api.Services, requests: 1);
        JsonElement request = Assert.Single(CapturedExport.Items(sent, "RequestData"));
        Assert.Contains(
            CapturedExport.Items(sent, "RemoteDependencyData"),
            item => item.ToString().Contains("[DailyPuzzles]") && Operation(item) == Operation(request));
    }

    [Fact]
    public async Task Health_IsNotTracedAndDoesNotTouchSql()
    {
        var export = new CapturedExport();
        int sqlCommands = 0;
        await using var api = WithTelemetry(fixture.Factory, export, configure: services =>
            services.ConfigureDbContext<AppDbContext>(options => options.AddInterceptors(new SqlCommandHook(_ =>
            {
                Interlocked.Increment(ref sqlCommands);
                return Task.CompletedTask;
            }))));
        using HttpClient client = api.CreateClient();

        Assert.Equal(HttpStatusCode.OK, await StatusOfAsync(client, "/api/health"));
        Assert.Equal(0, sqlCommands);

        // The second request proves that both counters work.
        Assert.Equal(HttpStatusCode.NotFound, await StatusOfAsync(client, "/api/leaderboard?date=2001-01-02"));
        Assert.NotEqual(0, sqlCommands);
        JsonElement request = Assert.Single(CapturedExport.Items(await export.FlushAsync(api.Services, requests: 1), "RequestData"));
        Assert.Contains("/api/leaderboard", Name(request));
    }

    [Fact]
    public async Task WithoutConnectionString_NothingIsRegistered()
    {
        await using var api = fixture.Factory.WithWebHostBuilder(builder =>
            builder.UseSetting(TelemetrySettings.ClientIdKey, CapturedExport.ClientId));
        using HttpClient client = api.CreateClient();

        Assert.Equal(HttpStatusCode.OK, await StatusOfAsync(client, "/api/health"));
        Assert.Null(api.Services.GetService<TracerProvider>());
        Assert.DoesNotContain(
            api.Services.GetServices<ILoggerProvider>(),
            provider => provider.GetType().FullName!.StartsWith("OpenTelemetry", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WithoutClientId_StartupFailsAndNamesTheSetting()
    {
        var export = new CapturedExport();
        await using var api = fixture.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting(TelemetrySettings.ConnectionStringKey, export.ConnectionString);
            builder.UseSetting(TelemetrySettings.ClientIdKey, "");
        });

        var error = Assert.Throws<InvalidOperationException>(() => api.CreateClient());

        Assert.Contains(TelemetrySettings.ClientIdKey, error.Message);
        Assert.DoesNotContain(export.ConnectionString, error.Message);
    }

    private static WebApplicationFactory<Program> WithTelemetry(
        WebApplicationFactory<Program> factory,
        CapturedExport export,
        ConcurrentQueue<string>? console = null,
        Action<IServiceCollection>? configure = null) =>
        factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting(TelemetrySettings.ConnectionStringKey, export.ConnectionString);
            builder.UseSetting(TelemetrySettings.ClientIdKey, CapturedExport.ClientId);
            builder.UseSetting("Hmac:SigningKey", HmacKey);
            builder.ConfigureTestServices(services =>
            {
                export.Attach(services);
                if (console is not null)
                {
                    services.AddSingleton(console);
                    services.AddLogging(logging => logging
                        .AddConsole(options => options.FormatterName = RecordingFormatter.FormatterName)
                        .AddConsoleFormatter<RecordingFormatter, ConsoleFormatterOptions>());
                }

                configure?.Invoke(services);
            });
        });

    private static string Name(JsonElement item) =>
        item.GetProperty("data").GetProperty("baseData").GetProperty("name").GetString()!;

    private static string Operation(JsonElement item) =>
        item.GetProperty("tags").GetProperty("ai.operation.id").GetString()!;

    private static async Task<HttpStatusCode> StatusOfAsync(HttpClient client, string path)
    {
        using HttpResponseMessage response = await client.GetAsync(path);
        return response.StatusCode;
    }

    private async Task<DailyPuzzle> SeedPuzzleAsync(DateOnly date)
    {
        var puzzle = new DailyPuzzle
        {
            Id = Guid.CreateVersion7(),
            PuzzleDate = date,
            Difficulty = "Hard",
            Clues = Clues,
            Solution = Solution,
            ClueCount = 28,
            BlobArchivePath = DailyArchivePaths.GetBlobArchivePath(date),
            CreatedAtUtc = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)
        };
        await using var db = fixture.CreateDbContext();
        db.DailyPuzzles.Add(puzzle);
        await db.SaveChangesAsync();
        return puzzle;
    }

    private sealed class Faults
    {
        public bool DuplicateAttempt { get; set; }

        public string? FailWith { get; set; }

        // What SQL Server really says for the same duplicate: the text that must not be exported.
        public string SeenError { get; private set; } = "";

        public async Task BeforeAsync(string sql, LocalDbFixture fixture, Guid puzzleId, string oid)
        {
            if (FailWith is { } message)
            {
                throw new InvalidOperationException(message);
            }

            if (!DuplicateAttempt || !sql.Contains("INSERT INTO [DailyAttempts]", StringComparison.Ordinal))
            {
                return;
            }

            DuplicateAttempt = false;
            await InsertAsync(fixture, puzzleId, oid);
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => InsertAsync(fixture, puzzleId, oid));
            SeenError = error.InnerException!.Message;
        }

        private static async Task InsertAsync(LocalDbFixture fixture, Guid puzzleId, string oid)
        {
            await using var db = fixture.CreateDbContext();
            db.DailyAttempts.Add(new DailyAttempt
            {
                DailyPuzzleId = puzzleId,
                UserOid = oid,
                StartedAtUtc = new DateTime(2048, 3, 1, 8, 59, 0, DateTimeKind.Utc)
            });
            await db.SaveChangesAsync();
        }
    }

    private sealed class NoPublisher : IResultPublisher
    {
        public Task PublishAsync(GameResultMessage message, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class RecordingFormatter(ConcurrentQueue<string> lines) : ConsoleFormatter(FormatterName)
    {
        public const string FormatterName = "recording";

        public override void Write<TState>(in LogEntry<TState> logEntry, IExternalScopeProvider? scopeProvider, TextWriter textWriter) =>
            lines.Enqueue($"{logEntry.Category}: {logEntry.Formatter(logEntry.State, logEntry.Exception)} {logEntry.Exception}");
    }
}
