using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Festival.Messaging;

public static class MessagingRegistration
{
    public static void AddConsumer<T>(this IServiceCollection services, Func<IServiceProvider, Func<T, bool>> handler,
        bool runWorker) where T : PaymentMessage
    {
        services.AddSingleton(sp => new MessageConsumer<T>(sp.GetRequiredService<PaymentQueue>(), handler(sp),
            sp.GetRequiredService<ILogger<MessageConsumer<T>>>()));
        if (runWorker) services.AddHostedService(sp => sp.GetRequiredService<MessageConsumer<T>>());
    }

    public static void AddPublisher<T>(this IServiceCollection services, Func<IServiceProvider, Func<List<T>>> pending,
        Func<IServiceProvider, Action<Guid>> dispatched, bool runWorker) where T : PaymentMessage
    {
        services.AddSingleton(sp => new OutboxPublisher<T>(sp.GetRequiredService<PaymentQueue>(), pending(sp), dispatched(sp),
            sp.GetRequiredService<ILogger<OutboxPublisher<T>>>()));
        if (runWorker) services.AddHostedService(sp => sp.GetRequiredService<OutboxPublisher<T>>());
    }
}
