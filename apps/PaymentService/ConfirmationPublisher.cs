using System.Text.Json;
using Festival.Messaging;
using RabbitMQ.Client;

namespace PaymentService;

public sealed class ConfirmationPublisher(PaymentQueue queue, PaymentLedger ledger)
{
    public static CreateChannelOptions ConfirmedChannel => new(true, true);

    public async Task Publish(IChannel channel, PaymentSucceeded message, CancellationToken ct)
    {
        var properties = new BasicProperties
        {
            Persistent = true,
            ContentType = "application/json",
            Type = nameof(PaymentSucceeded),
            MessageId = message.PaymentId.ToString(),
            CorrelationId = message.ReservationId.ToString()
        };
        // With confirmation tracking, this awaits the broker's confirm and detects an unroutable publish.
        await channel.BasicPublishAsync("", queue.Name, mandatory: true, properties,
            JsonSerializer.SerializeToUtf8Bytes(message), ct);
        ledger.MarkDispatched(message.PaymentId);
    }
}

public sealed class ConfirmationWorker(PaymentQueue queue, PaymentLedger ledger, ConfirmationPublisher publisher,
    ILogger<ConfirmationWorker> logger) : QueueWorker(queue, logger)
{
    protected override CreateChannelOptions ChannelOptions => ConfirmationPublisher.ConfirmedChannel;

    protected override async Task Run(IChannel channel, CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        do
        {
            foreach (var payment in ledger.PendingDispatch())
                await publisher.Publish(channel, payment, ct);
        } while (await timer.WaitForNextTickAsync(ct) && channel.IsOpen);
    }
}
