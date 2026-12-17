using System.Text.Json;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Festival.Messaging;

public sealed class MessageConsumer<T>(PaymentQueue queue, Func<T, CancellationToken, Task<bool>> handle,
    ILogger<MessageConsumer<T>> logger)
    : QueueWorker<T>(queue, logger) where T : PaymentMessage
{
    protected override async Task Run(IChannel channel, CancellationToken ct)
    {
        await channel.BasicQosAsync(0, 1, global: false, ct);
        var consumer = new AsyncEventingBasicConsumer(channel);
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        consumer.ShutdownAsync += (_, _) => { stopped.TrySetResult(); return Task.CompletedTask; };
        consumer.UnregisteredAsync += (_, _) => { stopped.TrySetResult(); return Task.CompletedTask; };
        consumer.ReceivedAsync += async (_, delivery) =>
        {
            try
            {
                await Process(channel, delivery.DeliveryTag, delivery.BasicProperties.Type, delivery.Body, ct);
            }
            catch (Exception ex)
            {
                // Disposing the session returns an unacknowledged message to the queue.
                stopped.TrySetException(ex);
            }
        };
        await channel.BasicConsumeAsync(Route, autoAck: false, consumer: consumer, cancellationToken: ct);
        await stopped.Task.WaitAsync(ct);
    }

    public async Task Process(IChannel channel, ulong tag, string? type, ReadOnlyMemory<byte> body, CancellationToken ct)
    {
        T? message = null;
        try
        {
            if (type == typeof(T).Name) message = JsonSerializer.Deserialize<T>(body.Span);
        }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "Invalid JSON on {Route}", Route);
        }
        if (message is null || message.ReservationId == Guid.Empty || message.PaymentId == Guid.Empty)
        {
            await channel.BasicRejectAsync(tag, requeue: false, ct);
            return;
        }

        if (!await handle(message, ct))
        {
            logger.LogWarning("Rejected {Type} for reservation {ReservationId}, payment {PaymentId}",
                type, message.ReservationId, message.PaymentId);
            await channel.BasicRejectAsync(tag, requeue: false, ct);
            return;
        }
        await channel.BasicAckAsync(tag, multiple: false, ct);
    }
}
