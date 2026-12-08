using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;

namespace Festival.Messaging;

// Both endpoints must also recover when the broker was unavailable at startup.
public abstract class QueueWorker<T>(PaymentQueue queue, ILogger logger) : BackgroundService where T : PaymentMessage
{
    protected PaymentQueue Queue { get; } = queue;
    protected string Route => Queue.Route<T>();
    protected abstract Task Run(IChannel channel, CancellationToken ct);
    protected virtual CreateChannelOptions? ChannelOptions => null;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var connection = await Queue.Connect(stoppingToken);
                await using var channel = await connection.CreateChannelAsync(ChannelOptions, stoppingToken);
                await Queue.Declare(channel, Route, stoppingToken);
                await Run(channel, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "RabbitMQ worker interrupted. Reopening connection to {Queue}", Route);
            }
            await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
        }
    }
}
