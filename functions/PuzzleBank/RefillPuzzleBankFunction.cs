using LedgerSudoku.Core.Engine;
using LedgerSudoku.Core.PuzzleBank;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace LedgerSudoku.Functions.PuzzleBank;

public sealed class RefillPuzzleBankFunction(
    PuzzleBankRefiller refiller,
    ILogger<RefillPuzzleBankFunction> logger)
{
    private readonly PuzzleBankRefiller _refiller = refiller ?? throw new ArgumentNullException(nameof(refiller));
    private readonly ILogger<RefillPuzzleBankFunction> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    [Function("RefillPuzzleBank")]
    public async Task RunAsync(
        [TimerTrigger("%PuzzleBankSchedule%", RunOnStartup = false)] TimerInfo timerInfo,
        CancellationToken ct)
    {
        var generator = new PuzzleGenerator(new Random());
        RefillReport report = await _refiller.RunAsync(generator, ct).ConfigureAwait(false);

        _logger.LogInformation(
            "Puzzle bank refill finished: Added={Added}, Retired={Retired}, Deleted={Deleted}, Discarded={Discarded}, Generations={Generations}, ElapsedMs={ElapsedMs}, IsPastDue={IsPastDue}, DeficitEasy={DeficitEasy}, DeficitMedium={DeficitMedium}, DeficitHard={DeficitHard}, DeficitExpert={DeficitExpert}, DeficitMaster={DeficitMaster}",
            report.Added,
            report.Retired,
            report.Deleted,
            report.Discarded,
            report.Generations,
            report.ElapsedMs,
            timerInfo?.IsPastDue ?? false,
            report.Deficit.GetValueOrDefault(Difficulty.Easy),
            report.Deficit.GetValueOrDefault(Difficulty.Medium),
            report.Deficit.GetValueOrDefault(Difficulty.Hard),
            report.Deficit.GetValueOrDefault(Difficulty.Expert),
            report.Deficit.GetValueOrDefault(Difficulty.Master));
    }
}
