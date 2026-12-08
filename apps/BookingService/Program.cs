using Festival.Messaging;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace BookingService;

public static class Program
{
    public static Task Main(string[] args) => Build(args).RunAsync();

    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            ApplicationName = typeof(Program).Assembly.GetName().Name
        });
        configure?.Invoke(builder);
        builder.Services.AddControllers().AddJsonOptions(options =>
            options.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<ReservationStore>();
        builder.Services.AddSingleton<ReservationSaga>();
        builder.Services.AddSingleton<PaymentQueue>();
        var consume = builder.Configuration.GetValue("AutomaticConsumption", true);
        builder.Services.AddConsumer<PaymentSucceeded>(sp => sp.GetRequiredService<ReservationSaga>().Handle, consume);
        builder.Services.AddConsumer<PaymentRefunded>(sp => sp.GetRequiredService<ReservationSaga>().Handle, consume);
        builder.Services.AddPublisher<RefundPayment>(sp => sp.GetRequiredService<ReservationStore>().PendingRefunds,
            sp => sp.GetRequiredService<ReservationStore>().MarkRefundDispatched, builder.Configuration.GetValue("AutomaticDelivery", true));
        var app = builder.Build();
        app.Services.GetRequiredService<ReservationStore>().Initialize();
        app.MapControllers();
        return app;
    }
}
