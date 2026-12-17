using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Festival.Messaging;

public static class MessagingRegistration
{
    public static void AddConsumer<T>(this IServiceCollection services, Func<IServiceProvider, T, bool> handle,
        bool runWorker) where T : PaymentMessage =>
        services.AddConsumer<T>((sp, message, _) => Task.FromResult(handle(sp, message)), runWorker);

    public static void AddConsumer<T>(this IServiceCollection services,
        Func<IServiceProvider, T, CancellationToken, Task<bool>> handle, bool runWorker) where T : PaymentMessage
    {
        services.AddSingleton(sp => new MessageConsumer<T>(sp.GetRequiredService<PaymentQueue>(), async (message, ct) =>
        {
            using var scope = sp.CreateScope();
            return await handle(scope.ServiceProvider, message, ct);
        }, sp.GetRequiredService<ILogger<MessageConsumer<T>>>()));
        if (runWorker) services.AddHostedService(sp => sp.GetRequiredService<MessageConsumer<T>>());
    }

    public static void AddPublisher<T>(this IServiceCollection services, Func<IServiceProvider, List<T>> pending,
        Action<IServiceProvider, Guid> dispatched, bool runWorker) where T : PaymentMessage
    {
        services.AddSingleton(sp => new OutboxPublisher<T>(sp.GetRequiredService<PaymentQueue>(), () =>
        {
            using var scope = sp.CreateScope();
            return pending(scope.ServiceProvider);
        }, id =>
        {
            using var scope = sp.CreateScope();
            dispatched(scope.ServiceProvider, id);
        }, sp.GetRequiredService<ILogger<OutboxPublisher<T>>>()));
        if (runWorker) services.AddHostedService(sp => sp.GetRequiredService<OutboxPublisher<T>>());
    }
}
