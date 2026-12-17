using Festival.Messaging;
using RabbitMQ.Client;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace FestivalBooking.Tests;

internal sealed record BookingView(Guid Id, string Customer, string State);
internal sealed record PaymentView(Guid Id, Guid ReservationId, int AmountOre, int RefundCount, bool ConfirmationDispatched);

internal sealed class ScenarioClock : TimeProvider
{
    private readonly DateTimeOffset noon = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
    private int seconds;
    public void At(int minutes, int extraSeconds = 0) => Volatile.Write(ref seconds, minutes * 60 + extraSeconds);
    public override DateTimeOffset GetUtcNow() => noon.AddSeconds(Volatile.Read(ref seconds));
}

internal sealed class FestivalScenario : IAsyncDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("festival-scenario-");
    private readonly WebApplication booking;
    private readonly WebApplication payment;
    public ScenarioClock Clock { get; } = new();
    public HttpClient Booking { get; private set; } = null!;
    public HttpClient Payment { get; private set; } = null!;
    public string? StatusDuringRefund { get; private set; }

    private readonly string queueName = "festival.test." + Guid.NewGuid().ToString("N");
    private PaymentQueue Queue => payment.Services.GetRequiredService<PaymentQueue>();
    private IConnection broker = null!;
    private IChannel publisherChannel = null!;

    private FestivalScenario(int grace, string brokerUri)
    {
        booking = BookingService.Program.Build([], b =>
        {
            b.WebHost.UseTestServer();
            b.Logging.ClearProviders();
            b.Configuration["RabbitMQ:Uri"] = brokerUri;
            b.Configuration["RabbitMQ:Queue"] = queueName;
            b.Services.AddSingleton<TimeProvider>(Clock);
            b.Configuration["AutomaticConsumption"] = "false";
            b.Configuration["AutomaticDelivery"] = "false";
            b.Configuration["GraceMinutes"] = grace.ToString();
            b.Configuration["DemoEnabled"] = "true";
            b.Configuration["DatabasePath"] = Path.Combine(directory.FullName, "BookingDatabase.db");

        });
        payment = PaymentService.Program.Build([], b =>
        {
            b.WebHost.UseTestServer();
            b.Logging.ClearProviders();
            b.Configuration["RabbitMQ:Uri"] = brokerUri;
            b.Configuration["RabbitMQ:Queue"] = queueName;
            b.Configuration["DatabasePath"] = Path.Combine(directory.FullName, "PaymentDatabase.db");
            b.Configuration["AutomaticConsumption"] = "false";
            b.Configuration["AutomaticDelivery"] = "false";
        });
    }

    public static async Task<FestivalScenario> Start(int grace, string brokerUri)
    {
        var scenario = new FestivalScenario(grace, brokerUri);
        await scenario.booking.StartAsync();
        await scenario.payment.StartAsync();
        scenario.Booking = scenario.booking.GetTestClient();
        scenario.Payment = scenario.payment.GetTestClient();
        scenario.broker = await scenario.Queue.Connect(default);
        scenario.publisherChannel = await scenario.broker.CreateChannelAsync(OutboxPublisher<PaymentSucceeded>.ConfirmedChannel);
        foreach (var route in new[] { scenario.Queue.Route<PaymentSucceeded>(), scenario.Queue.Route<RefundPayment>(), scenario.Queue.Route<PaymentRefunded>() })
            await scenario.Queue.Declare(scenario.publisherChannel, route, default);
        return scenario;
    }

    public async Task<HttpResponseMessage> Attempt(Guid id, string customer) =>
        await Booking.PostAsJsonAsync("/reservations", new { reservationId = id, customer });

    public async Task<Guid> Reserve(string customer)
    {
        var id = Guid.NewGuid();
        using var response = await Attempt(id, customer);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return id;
    }

    public async Task<BookingView> Status(Guid id) =>
        (await Booking.GetFromJsonAsync<BookingView>($"/reservations/{id}"))!;

    public async Task<Guid> Charge(Guid id)
    {
        using var response = await Payment.PostAsJsonAsync("/payments", new { reservationId = id });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<PaymentView>())!.Id;
    }

    public async Task Deliver(Guid paymentId)
    {
        await ConfirmCharge(paymentId);
        var paymentRecord = await Ledger(paymentId);
        if ((await Status(paymentRecord.ReservationId)).State != "RefundPending") return;
        StatusDuringRefund = "RefundPending";
        await DispatchRefund();
        await ProcessRefund();
        await DispatchRefundEvent();
        await FinishRefund();
    }

    public async Task ConfirmCharge(Guid paymentId)
    {
        var record = await Ledger(paymentId);
        await payment.Services.GetRequiredService<OutboxPublisher<PaymentSucceeded>>()
            .Publish(publisherChannel, new(record.ReservationId, paymentId), default);
        await Consume<PaymentSucceeded>(booking);
    }

    public Task DispatchRefund() =>
        booking.Services.GetRequiredService<OutboxPublisher<RefundPayment>>().Flush(publisherChannel, default);

    public Task ProcessRefund(bool redelivered = false) => Consume<RefundPayment>(payment, redelivered);

    public Task DispatchRefundEvent() =>
        payment.Services.GetRequiredService<OutboxPublisher<PaymentRefunded>>().Flush(publisherChannel, default);

    public Task FinishRefund() => Consume<PaymentRefunded>(booking);

    public async Task InterruptRefundAfterCommit()
    {
        await using var channel = await broker.CreateChannelAsync();
        var delivery = await Receive<RefundPayment>(channel);
        var command = System.Text.Json.JsonSerializer.Deserialize<RefundPayment>(delivery.Body.Span)!;
        using var scope = payment.Services.CreateScope();
        Assert.True(scope.ServiceProvider.GetRequiredService<PaymentService.Services.PaymentProcessingService>().Refund(command));
        // Closing the channel after the local commit, before basic.ack, forces RabbitMQ redelivery.
    }

    public async Task ReplayRefundEvent(PaymentRefunded message)
    {
        await payment.Services.GetRequiredService<OutboxPublisher<PaymentRefunded>>().Publish(publisherChannel, message, default);
        await FinishRefund();
    }

    private async Task Consume<T>(WebApplication app, bool redelivered = false) where T : PaymentMessage
    {
        await using var channel = await broker.CreateChannelAsync();
        var delivery = await Receive<T>(channel);
        Assert.Equal(redelivered, delivery.Redelivered);
        await app.Services.GetRequiredService<MessageConsumer<T>>().Process(channel,
            delivery.DeliveryTag, delivery.BasicProperties.Type, delivery.Body, default);
    }

    private async Task<BasicGetResult> Receive<T>(IChannel channel) where T : PaymentMessage
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (true)
        {
            var delivery = await channel.BasicGetAsync(Queue.Route<T>(), autoAck: false, timeout.Token);
            if (delivery is not null) return delivery;
            await Task.Delay(20, timeout.Token);
        }
    }

    public async Task<PaymentView> Ledger(Guid id) =>
        (await Payment.GetFromJsonAsync<PaymentView>($"/payments/{id}"))!;

    public async ValueTask DisposeAsync()
    {
        await publisherChannel.DisposeAsync();
        await broker.DisposeAsync();
        Booking.Dispose();
        Payment.Dispose();
        await booking.DisposeAsync();
        await payment.DisposeAsync();
        directory.Delete(recursive: true);
    }
}
