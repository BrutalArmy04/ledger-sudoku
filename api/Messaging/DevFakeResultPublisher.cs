using System.Text.Json;
using LedgerSudoku.Core.Daily;

namespace LedgerSudoku.Api.Messaging;

public sealed class DevFakeResultPublisher(
    IServiceScopeFactory scopeFactory,
    ILogger<DevFakeResultPublisher> logger) : IResultPublisher
{
    private readonly IServiceScopeFactory _scopeFactory =
        scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));

    private readonly ILogger<DevFakeResultPublisher> _logger =
        logger ?? throw new ArgumentNullException(nameof(logger));

    public async Task PublishAsync(GameResultMessage message, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        string body = JsonSerializer.Serialize(message, GameResultMessage.JsonOptions);

        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        GameResultProcessor processor = scope.ServiceProvider.GetRequiredService<GameResultProcessor>();
        ProcessResult result = await processor.ProcessAsync(body, ct).ConfigureAwait(false);

        _logger.LogInformation(
            "DevFake processed game result: GameId={GameId}, Outcome={Outcome}, Reason={Reason}",
            message.GameId,
            result.Outcome,
            result.Reason);
    }
}
