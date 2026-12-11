using System.Reflection;
using LedgerSudoku.Api.Auth;
using LedgerSudoku.Core.Contracts;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddLedgerAuthentication(builder.Configuration, builder.Environment);

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.UseHttpsRedirection();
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
