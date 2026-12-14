using Festival.Messaging;

namespace PaymentService;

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
        builder.Services.AddControllers();
        builder.Services.AddSingleton<PaymentQueue>();
        builder.Services.AddSingleton<PaymentLedger>();
        var publish = builder.Configuration.GetValue("AutomaticDelivery", true);
        builder.Services.AddPublisher<PaymentSucceeded>(sp => sp.GetRequiredService<PaymentLedger>().PendingDispatch(),
            (sp, id) => sp.GetRequiredService<PaymentLedger>().MarkDispatched(id), publish);
        builder.Services.AddPublisher<PaymentRefunded>(sp => sp.GetRequiredService<PaymentLedger>().PendingRefundEvents(),
            (sp, id) => sp.GetRequiredService<PaymentLedger>().MarkRefundEventDispatched(id), publish);
        builder.Services.AddConsumer<RefundPayment>((sp, message) => sp.GetRequiredService<PaymentLedger>().Refund(message),
            builder.Configuration.GetValue("AutomaticConsumption", true));
        var app = builder.Build();
        app.Services.GetRequiredService<PaymentLedger>().Initialize();
        app.MapControllers();
        return app;
    }
}
