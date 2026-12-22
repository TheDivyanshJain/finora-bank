using Azure.Messaging.ServiceBus;
using FinoraBank.Ledger.Messaging;
using FinoraBank.Ledger.Services;

namespace FinoraBank.Accounts.Api.Messaging;

/// <summary>Publishes to the Azure Service Bus queue that the ledger Function listens on.</summary>
public sealed class ServiceBusTransferPublisher : ITransferPublisher, IAsyncDisposable
{
    private readonly ServiceBusClient _client;
    private readonly ServiceBusSender _sender;

    public ServiceBusTransferPublisher(string connectionString)
    {
        // Created once, because the outbox publishes several messages at the same time.
        _client = new ServiceBusClient(connectionString);
        _sender = _client.CreateSender(TransferRequested.QueueName);
    }

    public Task PublishAsync(TransferRequested message, CancellationToken ct)
    {
        return _sender.SendMessageAsync(
            new ServiceBusMessage(BinaryData.FromObjectAsJson(message))
            {
                // With duplicate detection on the queue, a message published twice is delivered once.
                MessageId = message.TransferId.ToString("N"),
                Subject = TransferRequested.MessageType,
                ContentType = "application/json"
            },
            ct);
    }

    public ValueTask DisposeAsync() => _client.DisposeAsync();
}

/// <summary>Local stand-in used when no Service Bus is configured: runs the same processor in this process.</summary>
public sealed class InProcessTransferPublisher(IServiceScopeFactory scopes) : ITransferPublisher
{
    public async Task PublishAsync(TransferRequested message, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<TransferProcessor>().ProcessAsync(message.TransferId, ct);
    }
}

public sealed class OutboxWorker(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<OutboxWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Outbox:WorkerEnabled", true))
        {
            return;
        }

        var batchSize = configuration.GetValue("Outbox:BatchSize", 100);
        var maxParallel = configuration.GetValue("Outbox:MaxParallel", 8);
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(configuration.GetValue("Outbox:PollMilliseconds", 1000)));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    // A full batch means more may be waiting, so carry on instead of sleeping until the next tick.
                    int sent;
                    do
                    {
                        await using var scope = scopes.CreateAsyncScope();
                        sent = await scope.ServiceProvider.GetRequiredService<OutboxDispatcher>()
                            .DispatchPendingAsync(stoppingToken, batchSize, maxParallel);
                    }
                    while (sent == batchSize);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Outbox dispatch failed");
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
