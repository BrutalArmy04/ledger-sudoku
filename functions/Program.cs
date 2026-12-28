using LedgerSudoku.Core.Daily;
using LedgerSudoku.Core.Data;
using LedgerSudoku.Core.PuzzleBank;
using LedgerSudoku.Functions.Hosting;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var builder = FunctionsApplication.CreateBuilder(args);

builder.AddLedgerTelemetry();

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException("ConnectionStrings:DefaultConnection is not configured.");
}

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseLedgerSqlServer(connectionString));

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.Configure<PuzzleBankOptions>(
    builder.Configuration.GetSection(PuzzleBankOptions.SectionName));
builder.Services.Configure<DailyPuzzleOptions>(
    builder.Configuration.GetSection(DailyPuzzleOptions.SectionName));
builder.Services.AddSingleton(BlobServiceClientFactory.Create(builder.Configuration));
builder.Services.AddSingleton<IPuzzleBankStore, BlobPuzzleBankStore>();
builder.Services.AddSingleton<IDailyArchiveStore, BlobDailyArchiveStore>();
builder.Services.AddSingleton<PuzzleBankRefiller>();
builder.Services.AddScoped<DailyPuzzleService>();
builder.Services.AddScoped<GameResultProcessor>();

builder.Build().Run();
