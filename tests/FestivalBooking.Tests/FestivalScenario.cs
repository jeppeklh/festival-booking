using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace FestivalBooking.Tests;

internal sealed record BookingView(Guid Id, string Customer, string State);
internal sealed record PaymentView(Guid Id, int AmountOre, int RefundCount, bool ConfirmationDelivered);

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

    private FestivalScenario(int grace)
    {
        booking = BookingService.Program.Build([], b =>
        {
            b.WebHost.UseTestServer();
            b.Logging.ClearProviders();
            b.Services.AddSingleton<TimeProvider>(Clock);
            b.Configuration["GraceMinutes"] = grace.ToString();
            b.Configuration["DatabasePath"] = Path.Combine(directory.FullName, "BookingDatabase.db");
            b.Services.AddHttpClient("PaymentService").ConfigurePrimaryHttpMessageHandler(
                () => new ObserveRefund(this, payment!.GetTestServer().CreateHandler()));
        });
        payment = PaymentService.Program.Build([], b =>
        {
            b.WebHost.UseTestServer();
            b.Logging.ClearProviders();
            b.Configuration["DatabasePath"] = Path.Combine(directory.FullName, "PaymentDatabase.db");
            b.Configuration["AutomaticDelivery"] = "false";
            b.Services.AddHttpClient("BookingService").ConfigurePrimaryHttpMessageHandler(
                () => booking.GetTestServer().CreateHandler());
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

    public static async Task<FestivalScenario> Start(int grace)
    {
        var scenario = new FestivalScenario(grace);
        await scenario.booking.StartAsync();
        await scenario.payment.StartAsync();
        scenario.Booking = scenario.booking.GetTestClient();
        scenario.Payment = scenario.payment.GetTestClient();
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
        using var response = await Payment.PostAsync($"/payments/{paymentId}/confirmations", null);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    public async Task<PaymentView> Ledger(Guid id) =>
        (await Payment.GetFromJsonAsync<PaymentView>($"/payments/{id}"))!;

    public async ValueTask DisposeAsync()
    {
        Booking.Dispose();
        Payment.Dispose();
        await booking.DisposeAsync();
        await payment.DisposeAsync();
        directory.Delete(recursive: true);
    }
}
