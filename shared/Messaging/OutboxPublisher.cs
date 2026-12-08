using System.Text.Json;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;

namespace Festival.Messaging;

public sealed class OutboxPublisher<T>(PaymentQueue queue, Func<List<T>> pending, Action<Guid> markDispatched,
    ILogger<OutboxPublisher<T>> logger) : QueueWorker<T>(queue, logger) where T : PaymentMessage
{
    public static CreateChannelOptions ConfirmedChannel => new(true, true);
    protected override CreateChannelOptions ChannelOptions => ConfirmedChannel;

    public async Task Publish(IChannel channel, T message, CancellationToken ct)
    {
        var properties = new BasicProperties
        {
            Persistent = true, ContentType = "application/json", Type = typeof(T).Name,
            MessageId = message.PaymentId.ToString(), CorrelationId = message.ReservationId.ToString()
        };
        await channel.BasicPublishAsync("", Route, mandatory: true, properties,
            JsonSerializer.SerializeToUtf8Bytes(message), ct);
        markDispatched(message.PaymentId);
    }

    public async Task Flush(IChannel channel, CancellationToken ct)
    {
        foreach (var message in pending())
            await Publish(channel, message, ct);
    }

    protected override async Task Run(IChannel channel, CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        do { await Flush(channel, ct); }
        while (await timer.WaitForNextTickAsync(ct) && channel.IsOpen);
    }
}
