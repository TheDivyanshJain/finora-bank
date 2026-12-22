using System.Text.Json;
using FinoraBank.Ledger.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace FinoraBank.Ledger.Messaging;

public sealed record TransferRequested(Guid TransferId)
{
    public const string MessageType = "TransferRequested";
    public const string QueueName = "transfers";
}

public interface ITransferPublisher
{
    Task PublishAsync(TransferRequested message, CancellationToken ct);
}

/// <summary>
/// Sends saved outbox messages to the queue. A message that fails to send stays in the table and is tried again,
/// so delivery is at least once and the consumer must be idempotent.
/// </summary>
public sealed class OutboxDispatcher(
    AccountsDbContext db, ITransferPublisher publisher, TimeProvider clock, ILogger<OutboxDispatcher> logger)
{
    public async Task<int> DispatchPendingAsync(CancellationToken ct, int batchSize = 20, int maxParallel = 1)
    {
        var pending = await db.OutboxMessages
            .Where(m => m.SentAtUtc == null)
            .OrderBy(m => m.Id)
            .Take(batchSize)
            .ToListAsync(ct);

        // Only the publisher runs in parallel. This class's DbContext is not touched again until the single save.
        var sent = 0;
        await Parallel.ForEachAsync(
            pending,
            new ParallelOptions { MaxDegreeOfParallelism = maxParallel, CancellationToken = ct },
            async (message, token) =>
            {
                try
                {
                    await publisher.PublishAsync(JsonSerializer.Deserialize<TransferRequested>(message.Payload)!, token);
                    message.SentAtUtc = clock.GetUtcNow().UtcDateTime;
                    Interlocked.Increment(ref sent);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    message.Attempts++;
                    logger.LogError(ex, "Outbox message {MessageId} could not be published", message.Id);
                }
            });

        // One save for the batch. If it fails, the batch is published again later, which the consumer absorbs.
        await db.SaveChangesAsync(ct);
        return sent;
    }
}
