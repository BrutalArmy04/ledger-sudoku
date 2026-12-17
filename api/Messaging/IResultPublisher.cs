using LedgerSudoku.Core.Daily;

namespace LedgerSudoku.Api.Messaging;

public interface IResultPublisher
{
    Task PublishAsync(GameResultMessage message, CancellationToken ct = default);
}
