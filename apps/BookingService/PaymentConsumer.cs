using System.Text.Json;
using Festival.Messaging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace BookingService;

public sealed class PaymentConsumer(PaymentQueue queue, IServiceScopeFactory scopes, ILogger<PaymentConsumer> logger)
    : QueueWorker(queue, logger)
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
                await Process(channel, delivery.DeliveryTag, delivery.Body, ct);
            }
            catch (Exception ex)
            {
                // Disposing the session returns an unacknowledged message to the queue.
                stopped.TrySetException(ex);
            }
        };
        await channel.BasicConsumeAsync(Queue.Name, autoAck: false, consumer: consumer, cancellationToken: ct);
        await stopped.Task.WaitAsync(ct);
    }

    public async Task Process(IChannel channel, ulong tag, ReadOnlyMemory<byte> body, CancellationToken ct)
    {
        PaymentSucceeded? message = null;
        try
        {
            message = JsonSerializer.Deserialize<PaymentSucceeded>(body.Span);
        }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "Invalid PaymentSucceeded JSON");
        }
        if (message is null || message.ReservationId == Guid.Empty || message.PaymentId == Guid.Empty)
        {
            await channel.BasicRejectAsync(tag, requeue: false, ct);
            return;
        }

        using var scope = scopes.CreateScope();
        var saga = scope.ServiceProvider.GetRequiredService<ReservationSaga>();
        var reservation = await saga.ConfirmPayment(message.ReservationId, message.PaymentId, ct);
        if (reservation is null || reservation.PaymentId != message.PaymentId)
        {
            logger.LogWarning("No matching reservation for payment {PaymentId}", message.PaymentId);
            await channel.BasicRejectAsync(tag, requeue: false, ct);
            return;
        }
        await channel.BasicAckAsync(tag, multiple: false, ct);
    }
}
