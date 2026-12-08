using Microsoft.Extensions.Configuration;
using RabbitMQ.Client;

namespace Festival.Messaging;

public sealed class PaymentQueue(IConfiguration configuration)
{
    public string Name { get; } = configuration["RabbitMQ:Queue"] ?? "festival.booking.payment-succeeded";
    public string Route<T>() where T : PaymentMessage
    {
        if (typeof(T) == typeof(PaymentSucceeded)) return Name;
        if (typeof(T) == typeof(RefundPayment)) return Name + ".refund-payment";
        if (typeof(T) == typeof(PaymentRefunded)) return Name + ".payment-refunded";
        throw new NotSupportedException(typeof(T).Name);
    }

    public Task<IConnection> Connect(CancellationToken ct)
    {
        var factory = new ConnectionFactory
        {
            Uri = new Uri(configuration["RabbitMQ:Uri"] ?? "amqp://festival:festival@127.0.0.1:5672"),
            AutomaticRecoveryEnabled = false
        };
        return factory.CreateConnectionAsync(ct);
    }

    public async Task Declare(IChannel channel, string route, CancellationToken ct)
    {
        var rejected = route + ".rejected";
        await channel.QueueDeclareAsync(rejected, durable: true, exclusive: false, autoDelete: false,
            cancellationToken: ct);
        var arguments = new Dictionary<string, object?>
        {
            ["x-dead-letter-exchange"] = "",
            ["x-dead-letter-routing-key"] = rejected
        };
        await channel.QueueDeclareAsync(route, durable: true, exclusive: false, autoDelete: false,
            arguments: arguments, cancellationToken: ct);
    }
}
