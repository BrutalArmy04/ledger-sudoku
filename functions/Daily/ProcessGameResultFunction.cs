using Azure.Messaging.ServiceBus;
using LedgerSudoku.Core.Daily;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace LedgerSudoku.Functions.Daily;

public sealed class ProcessGameResultFunction(
    GameResultProcessor processor,
    ILogger<ProcessGameResultFunction> logger)
{
    private readonly GameResultProcessor _processor =
        processor ?? throw new ArgumentNullException(nameof(processor));

    private readonly ILogger<ProcessGameResultFunction> _logger =
        logger ?? throw new ArgumentNullException(nameof(logger));

    [Function("ProcessGameResult")]
    public async Task RunAsync(
        [ServiceBusTrigger("game-results", Connection = "ServiceBus", AutoCompleteMessages = false)]
        ServiceBusReceivedMessage message,
        ServiceBusMessageActions actions,
        CancellationToken ct)
    {
        string body = message.Body.ToString();
        ProcessResult result = await _processor.ProcessAsync(body, ct).ConfigureAwait(false);

        switch (result.Outcome)
        {
            case ProcessOutcome.Accepted:
            case ProcessOutcome.Duplicate:
                await actions.CompleteMessageAsync(message, ct).ConfigureAwait(false);
                break;

            case ProcessOutcome.DeadLetter:
                await actions.DeadLetterMessageAsync(
                    message,
                    deadLetterReason: result.Reason ?? "invalid-result",
                    cancellationToken: ct).ConfigureAwait(false);
                break;

            default:
                throw new InvalidOperationException($"Unexpected process outcome '{result.Outcome}'.");
        }

        _logger.LogInformation(
            "Processed game result message: MessageId={MessageId}, DeliveryCount={DeliveryCount}, Outcome={Outcome}, Reason={Reason}",
            message.MessageId,
            message.DeliveryCount,
            result.Outcome,
            result.Reason);
    }
}
