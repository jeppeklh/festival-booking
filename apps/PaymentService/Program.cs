using Festival.Messaging;
using Festival.Storage;
using Microsoft.EntityFrameworkCore;
using PaymentService.Persistence;
using PaymentService.Services;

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
        builder.Services.AddSwaggerGen();
        builder.Services.AddControllers();
        builder.Services.AddSingleton<PaymentQueue>();
        var connection = FestivalDbContext.ConnectionString(builder.Configuration["DatabasePath"] ?? "PaymentDatabase.db");
        builder.Services.AddDbContext<PaymentDbContext>(options => options.UseSqlite(connection));
        builder.Services.AddScoped<PaymentRepository>();
        builder.Services.AddScoped<PaymentProcessingService>();
        var publish = builder.Configuration.GetValue("AutomaticDelivery", true);
        builder.Services.AddPublisher<PaymentSucceeded>(sp => sp.GetRequiredService<PaymentRepository>().PendingConfirmations(),
            (sp, id) => sp.GetRequiredService<PaymentRepository>().MarkConfirmationDispatched(id), publish);
        builder.Services.AddPublisher<PaymentRefunded>(sp => sp.GetRequiredService<PaymentRepository>().PendingRefundEvents(),
            (sp, id) => sp.GetRequiredService<PaymentRepository>().MarkRefundDispatched(id), publish);
        builder.Services.AddConsumer<RefundPayment>((sp, command) => sp.GetRequiredService<PaymentProcessingService>().Refund(command),
            builder.Configuration.GetValue("AutomaticConsumption", true));
        var app = builder.Build();
        using (var scope = app.Services.CreateScope())
            scope.ServiceProvider.GetRequiredService<PaymentDbContext>().Database.Migrate();
        app.UseSwagger();
        app.UseSwaggerUI(options => options.DocumentTitle = "PaymentService · Swagger UI");
        app.MapGet("/", () => Results.Redirect("/swagger/index.html")).ExcludeFromDescription();
        app.MapControllers();
        return app;
    }
}
