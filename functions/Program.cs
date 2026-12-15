using LedgerSudoku.Core.PuzzleBank;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var builder = FunctionsApplication.CreateBuilder(args);

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.Configure<PuzzleBankOptions>(
    builder.Configuration.GetSection(PuzzleBankOptions.SectionName));
builder.Services.AddSingleton(BlobServiceClientFactory.Create(builder.Configuration));
builder.Services.AddSingleton<IPuzzleBankStore, BlobPuzzleBankStore>();
builder.Services.AddSingleton<PuzzleBankRefiller>();

builder.Build().Run();
