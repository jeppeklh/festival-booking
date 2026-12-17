using System.Net;
using System.Net.Http.Json;
using Xunit;
using Xunit.Abstractions;

namespace FestivalBooking.Tests;

[Collection("RabbitMQ")]
public sealed class ReservationSagaTests(ITestOutputHelper output, BrokerFixture broker)
{
    [Theory]
    [InlineData(0, 6, "Refunded", "Ny køber", 1)]
    [InlineData(2, 6, "Confirmed", "Reservationsindehaver", 0)]
    [InlineData(0, 8, "Refunded", "Ny køber", 1)]
    [InlineData(2, 8, "Refunded", "Ledig", 1)]
    public async Task LateConfirmation(int grace, int arrival, string expectedState, string expectedOwner, int refunds)
    {
        await using var scenario = await FestivalScenario.Start(grace, broker.Uri);
        var first = await scenario.Reserve("Reservationsindehaver");
        scenario.Clock.At(4);
        var firstPayment = await scenario.Charge(first);
        Assert.False((await scenario.Ledger(firstPayment)).ConfirmationDispatched);
        scenario.Clock.At(5, 30);
        var intermediate = await scenario.Status(first);
        Assert.Equal(grace == 0 ? "Expired" : "AwaitingPayment", intermediate.State);
        var second = Guid.NewGuid();
        using var attempt = await scenario.Attempt(second, "Ny køber");
        Assert.Equal(grace == 0 ? HttpStatusCode.Created : HttpStatusCode.Conflict, attempt.StatusCode);
        if (attempt.IsSuccessStatusCode)
            await scenario.Deliver(await scenario.Charge(second));

        scenario.Clock.At(arrival);
        await scenario.Deliver(firstPayment);
        await scenario.Deliver(firstPayment);
        var final = await scenario.Status(first);
        var ledger = await scenario.Ledger(firstPayment);
        if (refunds == 1) Assert.Equal("RefundPending", scenario.StatusDuringRefund);
        Assert.Equal(expectedState, final.State);
        Assert.Equal(refunds, ledger.RefundCount);
        Assert.True(ledger.ConfirmationDispatched);

        var owner = "Ledig";
        if (final.State == "Confirmed") owner = final.Customer;
        if (attempt.IsSuccessStatusCode)
        {
            var secondStatus = await scenario.Status(second);
            Assert.Equal("Confirmed", secondStatus.State);
            owner = secondStatus.Customer;
        }
        Assert.Equal(expectedOwner, owner);
        if (owner == "Ledig") await scenario.Reserve("Kontrol af ledighed");
        var states = new[] { intermediate.State, scenario.StatusDuringRefund, final.State };
        var trace = string.Join(" → ", states.Where(state => state is not null));
        output.WriteLine($"Forlængelse {grace} min | svar 12:{arrival:D2} | første kunde {trace} | næste køber HTTP {(int)attempt.StatusCode} | billet: {owner} | refunderinger: {ledger.RefundCount}");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task TimelyPaymentSurvivesDuplicateReplies(int grace)
    {
        await using var scenario = await FestivalScenario.Start(grace, broker.Uri);
        var reservation = await scenario.Reserve("Køber");
        scenario.Clock.At(4);
        var payment = await scenario.Charge(reservation);
        Assert.Equal(payment, await scenario.Charge(reservation));
        await scenario.Deliver(payment);
        scenario.Clock.At(8);
        await scenario.Deliver(payment);
        Assert.Equal("Confirmed", (await scenario.Status(reservation)).State);
        Assert.Equal(0, (await scenario.Ledger(payment)).RefundCount);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task FinalDeadlineIsExclusiveAndNoReplyLeavesPaymentUnresolved(int grace)
    {
        await using var scenario = await FestivalScenario.Start(grace, broker.Uri);
        var first = await scenario.Reserve("Første");
        scenario.Clock.At(4);
        var payment = await scenario.Charge(first);
        scenario.Clock.At(4 + grace, 59);
        using var before = await scenario.Attempt(Guid.NewGuid(), "Næste");
        Assert.Equal(HttpStatusCode.Conflict, before.StatusCode);
        scenario.Clock.At(5 + grace);
        Assert.Equal("Expired", (await scenario.Status(first)).State);
        Assert.False((await scenario.Ledger(payment)).ConfirmationDispatched);
        Assert.Equal(0, (await scenario.Ledger(payment)).RefundCount);
        await scenario.Reserve("Næste");
        await scenario.Deliver(payment);
        Assert.Equal("Refunded", (await scenario.Status(first)).State);
    }

    [Fact]
    public async Task PaymentTakenAfterExpiryIsRefundedAndNewBuyerKeepsTicket()
    {
        await using var scenario = await FestivalScenario.Start(0, broker.Uri);
        var first = await scenario.Reserve("Første");
        scenario.Clock.At(5, 30);
        var second = await scenario.Reserve("Ny køber");
        await scenario.Deliver(await scenario.Charge(second));
        Assert.Equal("Expired", (await scenario.Status(first)).State);
        scenario.Clock.At(6);
        var latePayment = await scenario.Charge(first);
        await scenario.Deliver(latePayment);
        await scenario.Deliver(latePayment);
        Assert.Equal("Confirmed", (await scenario.Status(second)).State);
        Assert.Equal("Refunded", (await scenario.Status(first)).State);
        Assert.Equal(1, (await scenario.Ledger(latePayment)).RefundCount);
    }

    [Fact]
    public async Task DelayedDemoConfirmationLeavesThePaidReservationWaiting()
    {
        await using var scenario = await FestivalScenario.Start(0, broker.Uri);
        using var response = await scenario.Booking.PostAsync("/demo/reservations?delayConfirmation=true", null);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var id = (await response.Content.ReadFromJsonAsync<BookingView>())!.Id;
        var payment = await scenario.Charge(id);

        var confirmation = scenario.ConfirmCharge(payment);
        await Task.WhenAny(confirmation, Task.Delay(TimeSpan.FromSeconds(1)));
        Assert.True((await scenario.Ledger(payment)).ConfirmationDispatched);
        Assert.Equal("AwaitingPayment", (await scenario.Status(id)).State);

        await confirmation.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal("Confirmed", (await scenario.Status(id)).State);
        Assert.Equal(0, (await scenario.Ledger(payment)).RefundCount);
    }

    [Fact]
    public async Task DemoPurchasesCanRepeatWithoutTakingTheLastTicket()
    {
        await using var scenario = await FestivalScenario.Start(0, broker.Uri);
        async Task<Guid> BuyDemoTicket()
        {
            using var response = await scenario.Booking.PostAsync("/demo/reservations", null);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var id = (await response.Content.ReadFromJsonAsync<BookingView>())!.Id;
            await scenario.Deliver(await scenario.Charge(id));
            Assert.Equal("Confirmed", (await scenario.Status(id)).State);
            return id;
        }

        var firstDemo = await BuyDemoTicket();
        var lastTicket = await scenario.Reserve("Køber");
        await scenario.Deliver(await scenario.Charge(lastTicket));
        var secondDemo = await BuyDemoTicket();

        Assert.NotEqual(firstDemo, secondDemo);
        Assert.Equal("Confirmed", (await scenario.Status(firstDemo)).State);
        Assert.Equal("Confirmed", (await scenario.Status(lastTicket)).State);
        using var attempt = await scenario.Attempt(Guid.NewGuid(), "Ny køber");
        Assert.Equal(HttpStatusCode.Conflict, attempt.StatusCode);
    }

    [Fact]
    public async Task ConcurrentCustomersCannotBothReserve()
    {
        await using var scenario = await FestivalScenario.Start(0, broker.Uri);
        var ids = new[] { Guid.NewGuid(), Guid.NewGuid() };
        var results = await Task.WhenAll(ids.Select((id, i) => Task.Run(() => scenario.Attempt(id, $"Køber {i}"))));
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.Conflict);
        var winner = Array.FindIndex(results, r => r.IsSuccessStatusCode);
        Assert.Equal("AwaitingPayment", (await scenario.Status(ids[winner])).State);
        using var missing = await scenario.Booking.GetAsync($"/reservations/{ids[1 - winner]}");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        foreach (var result in results) result.Dispose();
    }

    [Fact]
    public async Task RedeliveredRefundCommandAndDuplicateReceiptDoNotPayTwice()
    {
        await using var scenario = await FestivalScenario.Start(0, broker.Uri);
        var first = await scenario.Reserve("Første");
        scenario.Clock.At(4);
        var payment = await scenario.Charge(first);
        scenario.Clock.At(6);
        await scenario.ConfirmCharge(payment);
        await scenario.DispatchRefund();
        await scenario.InterruptRefundAfterCommit();
        Assert.Equal("RefundPending", (await scenario.Status(first)).State);
        Assert.Equal(1, (await scenario.Ledger(payment)).RefundCount);
        await scenario.ProcessRefund(redelivered: true);
        await scenario.DispatchRefundEvent();
        await scenario.FinishRefund();
        await scenario.ReplayRefundEvent(new(first, payment));
        Assert.Equal("Refunded", (await scenario.Status(first)).State);
        Assert.Equal(1, (await scenario.Ledger(payment)).RefundCount);
    }

    [Fact]
    public async Task AnotherBuyerIsConfirmedWhileFirstRefundWaitsInQueue()
    {
        await using var scenario = await FestivalScenario.Start(0, broker.Uri);
        var first = await scenario.Reserve("Første");
        scenario.Clock.At(4);
        var firstPayment = await scenario.Charge(first);
        scenario.Clock.At(5, 30);
        var second = await scenario.Reserve("Ny køber");
        var secondPayment = await scenario.Charge(second);
        scenario.Clock.At(6);
        await scenario.ConfirmCharge(firstPayment);
        await scenario.DispatchRefund();
        // Leave the refund command in RabbitMQ while booking handles another customer's payment.
        await scenario.ConfirmCharge(secondPayment);
        Assert.Equal("Confirmed", (await scenario.Status(second)).State);
        Assert.Equal("RefundPending", (await scenario.Status(first)).State);
        Assert.Equal(0, (await scenario.Ledger(firstPayment)).RefundCount);

        await scenario.ProcessRefund();
        await scenario.DispatchRefundEvent();
        await scenario.FinishRefund();
        Assert.Equal("Refunded", (await scenario.Status(first)).State);
        Assert.Equal(1, (await scenario.Ledger(firstPayment)).RefundCount);
    }
}
