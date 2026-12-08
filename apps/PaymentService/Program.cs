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
        builder.Services.AddSingleton<ConfirmationPublisher>();
        if (builder.Configuration.GetValue("AutomaticDelivery", true))
            builder.Services.AddHostedService<ConfirmationWorker>();
        var app = builder.Build();
        app.Services.GetRequiredService<PaymentLedger>().Initialize();
        app.MapControllers();
        return app;
    }
}
