using LedgerSudoku.Core.Daily;
using LedgerSudoku.Core.Engine;
using LedgerSudoku.Core.Entities;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace LedgerSudoku.Functions.Daily;

public sealed class GenerateDailyPuzzleFunction(
    DailyPuzzleService dailyPuzzleService,
    TimeProvider timeProvider,
    ILogger<GenerateDailyPuzzleFunction> logger)
{
    private readonly DailyPuzzleService _dailyPuzzleService =
        dailyPuzzleService ?? throw new ArgumentNullException(nameof(dailyPuzzleService));

    private readonly TimeProvider _timeProvider =
        timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));

    private readonly ILogger<GenerateDailyPuzzleFunction> _logger =
        logger ?? throw new ArgumentNullException(nameof(logger));

    [Function("GenerateDailyPuzzle")]
    public async Task RunAsync(
        [TimerTrigger("%DailyPuzzleSchedule%", RunOnStartup = false)] TimerInfo timerInfo,
        CancellationToken ct)
    {
        DateOnly today = DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime);
        var generator = new PuzzleGenerator(new Random());
        DailyPuzzle puzzle = await _dailyPuzzleService
            .EnsureForDateAsync(today, generator, ct)
            .ConfigureAwait(false);

        _logger.LogInformation(
            "Daily puzzle ensured: Date={Date}, DailyPuzzleId={DailyPuzzleId}, Difficulty={Difficulty}, ClueCount={ClueCount}, CreatedAtUtc={CreatedAtUtc}, IsPastDue={IsPastDue}",
            puzzle.PuzzleDate.ToString("yyyy-MM-dd"),
            puzzle.Id,
            puzzle.Difficulty,
            puzzle.ClueCount,
            puzzle.CreatedAtUtc,
            timerInfo?.IsPastDue ?? false);
    }
}
