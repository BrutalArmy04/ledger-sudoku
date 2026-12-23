using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using LedgerSudoku.Core.Data;
using LedgerSudoku.Core.Entities;
using LedgerSudoku.Tests.Fixtures;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LedgerSudoku.Tests.Data;

[Collection(LocalDbCollection.Name)]
public sealed class SqlRetryTests(LocalDbFixture fixture)
{
    [Fact]
    public void ApiDbContext_UsesRetryPolicySizedForServerlessResume()
    {
        using IServiceScope scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        IExecutionStrategy strategy = db.Database.CreateExecutionStrategy();

        var retrying = Assert.IsType<SqlServerRetryingExecutionStrategy>(strategy);
        Assert.Equal(6, ReadProtected<int>(retrying, "MaxRetryCount"));
        Assert.Equal(TimeSpan.FromSeconds(15), ReadProtected<TimeSpan>(retrying, "MaxRetryDelay"));
    }

    [Fact]
    public async Task DatabaseUnavailableOnce_ReadUpdateAndInsertAllRecover()
    {
        string oid = $"retry-{Guid.NewGuid():N}";
        DateTime nowUtc = DateTime.UtcNow;

        // Run together: each injected 40613 costs one retry delay of about 5 s.
        await Task.WhenAll(
            AssertRecoversAsync(db => db.Users.AsNoTracking().CountAsync(u => u.Oid == "retry-missing")),
            AssertRecoversAsync(db => db.Users
                .Where(u => u.Oid == "retry-missing")
                .ExecuteUpdateAsync(setters => setters.SetProperty(u => u.LastSeenAtUtc, nowUtc))),
            AssertRecoversAsync(db =>
            {
                db.Users.Add(new User
                {
                    Oid = oid,
                    DisplayName = "Retry",
                    CreatedAtUtc = nowUtc,
                    LastSeenAtUtc = nowUtc
                });
                return db.SaveChangesAsync();
            }));

        await using AppDbContext verify = fixture.CreateDbContext();
        Assert.Equal(1, await verify.Users.CountAsync(u => u.Oid == oid));
    }

    [Fact]
    public async Task PostGame_ReplyLostAfterInsert_ReturnsDuplicateAndStoresOneRow()
    {
        var interceptor = new LostReplyInterceptor("INSERT INTO [Games]");
        await using WebApplicationFactory<Program> factory = CreateFactory(interceptor);
        using HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", $"dev:retry-{Guid.NewGuid():N}:Retry");

        Guid gameId = Guid.NewGuid();
        DateTimeOffset finishedAtUtc = DateTimeOffset.UtcNow.AddMinutes(-1);

        using HttpResponseMessage response = await client.PostAsJsonAsync("/api/games", new
        {
            id = gameId,
            difficulty = "Hard",
            result = "Won",
            startedAtUtc = finishedAtUtc.AddMinutes(-5),
            finishedAtUtc,
            seconds = 300,
            mistakes = 0,
            hintsUsed = 0
        });

        // The insert was committed, so the retry hits the primary key and reports a duplicate.
        Assert.True(interceptor.ReplyWasLost);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("duplicate", body.RootElement.GetProperty("status").GetString());

        await using AppDbContext verify = fixture.CreateDbContext();
        Assert.Equal(1, await verify.Games.CountAsync(g => g.Id == gameId));
    }

    [Fact]
    public async Task HealthReady_DatabaseUnavailable_Returns503AfterOneAttempt()
    {
        var interceptor = new FailingConnectionInterceptor(failures: int.MaxValue);
        await using WebApplicationFactory<Program> factory = CreateFactory(interceptor);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync("/api/health/ready");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(1, interceptor.Attempts);
    }

    private async Task AssertRecoversAsync(Func<AppDbContext, Task> operation)
    {
        var interceptor = new FailingConnectionInterceptor(failures: 1);
        var builder = new DbContextOptionsBuilder<AppDbContext>();
        builder.UseLedgerSqlServer(fixture.ConnectionString);
        builder.AddInterceptors(interceptor);

        await using var db = new AppDbContext(builder.Options);
        await operation(db);

        Assert.Equal(2, interceptor.Attempts);
    }

    private WebApplicationFactory<Program> CreateFactory(IInterceptor interceptor) =>
        fixture.Factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
                services.ConfigureDbContext<AppDbContext>(options => options.AddInterceptors(interceptor))));

    private static T ReadProtected<T>(ExecutionStrategy strategy, string propertyName) =>
        (T)typeof(ExecutionStrategy)
            .GetProperty(propertyName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!
            .GetValue(strategy)!;
}
