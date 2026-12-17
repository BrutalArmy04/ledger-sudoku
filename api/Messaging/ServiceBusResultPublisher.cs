using System.Text.Json;
using Azure.Messaging.ServiceBus;
using LedgerSudoku.Core.Daily;

namespace LedgerSudoku.Api.Messaging;

public sealed class ServiceBusResultPublisher(ServiceBusSender sender) : IResultPublisher
{
    public const string JsonContentType = "application/json";

    private readonly ServiceBusSender _sender = sender ?? throw new ArgumentNullException(nameof(sender));

    public async Task PublishAsync(GameResultMessage message, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(message, GameResultMessage.JsonOptions);
        var sbMessage = new ServiceBusMessage(BinaryData.FromBytes(payload))
        {
            MessageId = message.GameId.ToString("D"),
            ContentType = JsonContentType
        };

        await _sender.SendMessageAsync(sbMessage, ct).ConfigureAwait(false);
    }
}
