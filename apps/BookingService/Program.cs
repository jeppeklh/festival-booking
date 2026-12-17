using BookingService.Messaging;
using BookingService.Persistence;
using BookingService.Services;
using Festival.Messaging;
using Festival.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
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
        builder.Services.AddSwaggerGen();
        builder.Services.AddControllers().AddJsonOptions(options =>
            options.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
        builder.Services.TryAddSingleton(TimeProvider.System);
        var connection = FestivalDbContext.ConnectionString(builder.Configuration["DatabasePath"] ?? "BookingDatabase.db");
        builder.Services.AddDbContext<BookingDbContext>(options => options.UseSqlite(connection)
            .UseSeeding((context, _) => ((BookingDbContext)context).SeedAndRecoverRefunds()));
        builder.Services.AddSingleton(new ReservationPolicy(builder.Configuration.GetValue<int>("GraceMinutes")));
        builder.Services.AddScoped<ReservationRepository>();
        builder.Services.AddScoped<ReservationService>();
        builder.Services.AddScoped<ReservationSaga>();
        builder.Services.AddSingleton<PaymentQueue>();
        var consume = builder.Configuration.GetValue("AutomaticConsumption", true);
        var demoEnabled = builder.Configuration.GetValue<bool>("DemoEnabled");
        if (demoEnabled) builder.Services.AddMemoryCache();
        builder.Services.AddConsumer<PaymentSucceeded>(async (sp, message, ct) =>
        {
            // Wait before opening the reservation transaction or acknowledging the delivery.
            if (demoEnabled && sp.GetRequiredService<IMemoryCache>().Get(message.ReservationId) is Task delay)
                await delay.WaitAsync(ct);
            return sp.GetRequiredService<ReservationSaga>().Handle(message);
        }, consume);
        builder.Services.AddConsumer<PaymentRefunded>((sp, message) => sp.GetRequiredService<ReservationSaga>().Handle(message), consume);
        builder.Services.AddPublisher<RefundPayment>(sp => sp.GetRequiredService<ReservationRepository>().PendingRefunds(),
            (sp, id) => sp.GetRequiredService<ReservationRepository>().MarkRefundDispatched(id), builder.Configuration.GetValue("AutomaticDelivery", true));
        var app = builder.Build();
        using (var scope = app.Services.CreateScope())
            scope.ServiceProvider.GetRequiredService<BookingDbContext>().Database.Migrate();
        app.UseSwagger();
        app.UseSwaggerUI(options => options.DocumentTitle = "BookingService · Swagger UI");
        app.MapGet("/", () => Results.Redirect("/swagger/index.html")).ExcludeFromDescription();
        app.MapControllers();
        if (demoEnabled)
        {
            app.MapPost("/demo/reservations", (ReservationService service, IMemoryCache cache, bool delayConfirmation = false) =>
            {
                var reservation = service.ReserveDemo();
                if (delayConfirmation)
                {
                    var delay = TimeSpan.FromSeconds(10);
                    cache.Set(reservation.Id, Task.Delay(delay), delay);
                }
                return Results.Created($"/reservations/{reservation.Id}", new { reservation.Id });
            });
        }
        return app;
    }
}
