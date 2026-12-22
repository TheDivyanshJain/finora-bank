using Azure.Messaging.ServiceBus;
using FinoraBank.Ledger.Messaging;
using FinoraBank.Ledger.Services;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace FinoraBank.Ledger.Functions;

public class ProcessTransferFunction(TransferProcessor processor, ILogger<ProcessTransferFunction> logger)
{
    /// <summary>
    /// Runs once for each message on the transfers queue. An exception abandons the message, Service Bus delivers it
    /// again, and after the queue's maximum delivery count it moves to the dead-letter queue.
    /// </summary>
    [Function("ProcessTransfer")]
    public async Task Run(
        [ServiceBusTrigger(TransferRequested.QueueName, Connection = "ServiceBus")] ServiceBusReceivedMessage message,
        CancellationToken ct)
    {
        var request = message.Body.ToObjectFromJson<TransferRequested>()
            ?? throw new InvalidOperationException($"Message {message.MessageId} has no transfer in its body.");

        logger.LogInformation(
            "Processing transfer {TransferId}, delivery {DeliveryCount}", request.TransferId, message.DeliveryCount);

        await processor.ProcessAsync(request.TransferId, ct);
    }
}
