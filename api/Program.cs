using System.Reflection;
using LedgerSudoku.Api.Auth;
using LedgerSudoku.Api.Cors;
using LedgerSudoku.Api.Daily;
using LedgerSudoku.Api.Games;
using LedgerSudoku.Api.Hosting;
using LedgerSudoku.Api.Messaging;
using LedgerSudoku.Api.Puzzles;
using LedgerSudoku.Api.Users;
using LedgerSudoku.Core.Contracts;
using LedgerSudoku.Core.Daily;
using LedgerSudoku.Core.Data;
using LedgerSudoku.Core.PuzzleBank;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.AddLedgerTelemetry();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddLedgerAuthentication(builder.Configuration, builder.Environment);
bool corsEnabled = builder.Services.AddLedgerCors(builder.Configuration);

var (hmacKey, isEphemeralHmacKey) = HmacKeyResolver.Resolve(builder.Configuration, builder.Environment);
builder.Services.AddSingleton(new HmacTokenService(hmacKey));
builder.Services.AddLedgerMessaging(builder.Configuration, builder.Environment);

builder.Services.AddMemoryCache();
builder.Services.Configure<PuzzleBankOptions>(
    builder.Configuration.GetSection(PuzzleBankOptions.SectionName));
builder.Services.AddSingleton(BlobServiceClientFactory.Create(builder.Configuration));
builder.Services.AddSingleton<IPuzzleBankStore, BlobPuzzleBankStore>();
builder.Services.AddSingleton<PuzzleBankReader>();
builder.Services.AddSingleton<DailyReadCache>();
builder.Services.AddSingleton(FirstDailyDate.Read(builder.Configuration));

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException("ConnectionStrings:DefaultConnection is not configured.");
}

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseLedgerSqlServer(connectionString));

var app = builder.Build();

if (isEphemeralHmacKey)
{
    app.Logger.LogWarning(
        "Hmac:SigningKey is not configured; generated an ephemeral key for Development. Daily tokens will reset on restart. Set a persistent key with: dotnet user-secrets set \"Hmac:SigningKey\" \"<base64-32-byte-key>\" --project api");
}

app.UseLedgerHttps();

if (corsEnabled)
{
    app.UseCors(CorsRegistration.PolicyName);
}

app.UseAuthentication();
app.UseAuthorization();

var (version, commit) = ReadBuildMetadata();

app.MapGet("/api/health", (IHostEnvironment env) =>
    Results.Ok(new HealthResponse(
        Status: "healthy",
        Version: version,
        Commit: commit,
        Environment: env.EnvironmentName)));

if (app.Configuration.GetValue<bool>("Health:ExposeReadiness"))
{
    app.MapGet("/api/health/ready", async (AppDbContext db, CancellationToken ct) =>
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(3));

        try
        {
            db.Database.SetCommandTimeout(3);
            await db.Database.ExecuteSqlRawAsync("SELECT 1", timeoutCts.Token);
            return Results.Ok(new ReadinessResponse(
                Status: "ready",
                Checks: new Dictionary<string, string> { ["sql"] = "ok" }));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return Results.Json(
                new ReadinessResponse(
                    Status: "unhealthy",
                    Checks: new Dictionary<string, string> { ["sql"] = "unavailable" }),
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    });
}

app.MapGamesEndpoints();
app.MapPuzzlesEndpoints();
app.MapDailyEndpoints();
app.MapLeaderboardEndpoints();
app.MapMeEndpoints();

app.Run();

static (string Version, string Commit) ReadBuildMetadata()
{
    var info = typeof(Program).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
        ?.InformationalVersion;

    if (string.IsNullOrWhiteSpace(info))
    {
        return ("unknown", "unknown");
    }

    var plusIndex = info.IndexOf('+');
    if (plusIndex < 0)
    {
        return (info, "unknown");
    }

    return (info[..plusIndex], info[(plusIndex + 1)..]);
}

public partial class Program;
