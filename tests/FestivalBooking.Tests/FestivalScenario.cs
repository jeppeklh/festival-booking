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
internal sealed record PaymentView(Guid Id, int AmountOre, int RefundCount, bool ConfirmationDispatched);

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
    public bool LoseNextRefundResponse { get; set; }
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
            b.Configuration["GraceMinutes"] = grace.ToString();
            b.Configuration["DatabasePath"] = Path.Combine(directory.FullName, "BookingDatabase.db");
            b.Services.AddHttpClient("PaymentService").ConfigurePrimaryHttpMessageHandler(
                () => new ObserveRefund(this, payment!.GetTestServer().CreateHandler()));
        });
        payment = PaymentService.Program.Build([], b =>
        {
            b.WebHost.UseTestServer();
            b.Logging.ClearProviders();
            b.Configuration["RabbitMQ:Uri"] = brokerUri;
            b.Configuration["RabbitMQ:Queue"] = queueName;
            b.Configuration["DatabasePath"] = Path.Combine(directory.FullName, "PaymentDatabase.db");
            b.Configuration["AutomaticDelivery"] = "false";
        });
    }

    private sealed class ObserveRefund(FestivalScenario scenario, HttpMessageHandler next) : DelegatingHandler(next)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var reference = await request.Content!.ReadFromJsonAsync<PaymentService.ReservationReference>(ct);
            scenario.StatusDuringRefund = (await scenario.Status(reference!.ReservationId)).State;
            var response = await base.SendAsync(request, ct);
            if (!scenario.LoseNextRefundResponse) return response;
            scenario.LoseNextRefundResponse = false;
            response.Dispose();
            return new(HttpStatusCode.BadGateway);
        }
    }

    public static async Task<FestivalScenario> Start(int grace, string brokerUri)
    {
        var scenario = new FestivalScenario(grace, brokerUri);
        await scenario.booking.StartAsync();
        await scenario.payment.StartAsync();
        scenario.Booking = scenario.booking.GetTestClient();
        scenario.Payment = scenario.payment.GetTestClient();
        scenario.broker = await scenario.Queue.Connect(default);
        scenario.publisherChannel = await scenario.broker.CreateChannelAsync(PaymentService.ConfirmationPublisher.ConfirmedChannel);
        await scenario.Queue.Declare(scenario.publisherChannel, default);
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
        await Publish(paymentId);
        await ConsumeNext();
    }

    public async Task Publish(Guid paymentId)
    {
        var ledger = payment.Services.GetRequiredService<PaymentService.PaymentLedger>();
        var record = ledger.Get(paymentId)!;
        var publisher = payment.Services.GetRequiredService<PaymentService.ConfirmationPublisher>();
        await publisher.Publish(publisherChannel, new(record.ReservationId, paymentId), default);
    }

    public async Task ConsumeNext(bool expectRedelivery = false)
    {
        // Closing this channel after a failed handler returns its unacked delivery to the broker.
        await using var channel = await broker.CreateChannelAsync();
        BasicGetResult? delivery = null;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (delivery is null)
        {
            delivery = await channel.BasicGetAsync(Queue.Name, autoAck: false, timeout.Token);
            if (delivery is null) await Task.Delay(20, timeout.Token);
        }
        Assert.Equal(expectRedelivery, delivery.Redelivered);
        var consumer = booking.Services.GetRequiredService<BookingService.PaymentConsumer>();
        await consumer.Process(channel, delivery.DeliveryTag, delivery.Body, timeout.Token);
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
