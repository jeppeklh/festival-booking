using Microsoft.Extensions.Configuration;
using RabbitMQ.Client;

namespace Festival.Messaging;

public sealed record PaymentSucceeded(Guid ReservationId, Guid PaymentId);

public sealed class PaymentQueue(IConfiguration configuration)
{
    public string Name { get; } = configuration["RabbitMQ:Queue"] ?? "festival.booking.payment-succeeded";
    public string Rejected => Name + ".rejected";

    public Task<IConnection> Connect(CancellationToken ct)
    {
        var factory = new ConnectionFactory
        {
            Uri = new Uri(configuration["RabbitMQ:Uri"] ?? "amqp://festival:festival@127.0.0.1:5672"),
            AutomaticRecoveryEnabled = false
        };
        return factory.CreateConnectionAsync(ct);
    }

    public async Task Declare(IChannel channel, CancellationToken ct)
    {
        await channel.QueueDeclareAsync(Rejected, durable: true, exclusive: false, autoDelete: false,
            cancellationToken: ct);
        var arguments = new Dictionary<string, object?>
        {
            ["x-dead-letter-exchange"] = "",
            ["x-dead-letter-routing-key"] = Rejected
        };
        await channel.QueueDeclareAsync(Name, durable: true, exclusive: false, autoDelete: false,
            arguments: arguments, cancellationToken: ct);
    }
}
