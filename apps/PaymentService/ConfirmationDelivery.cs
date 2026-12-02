namespace PaymentService;

public sealed class ConfirmationDelivery(PaymentLedger ledger, IHttpClientFactory clients)
{
    public async Task<bool> Send(Guid id, CancellationToken ct)
    {
        var payment = ledger.Get(id);
        if (payment is null) return false;
        using var client = clients.CreateClient("BookingService");
        using var response = await client.PostAsJsonAsync(
            $"reservations/{payment.ReservationId}/payment-confirmations", new { paymentId = id }, ct);
        response.EnsureSuccessStatusCode();
        ledger.MarkDelivered(id);
        return true;
    }
}

public sealed class ConfirmationWorker(PaymentLedger ledger, ConfirmationDelivery delivery,
    ILogger<ConfirmationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            foreach (var id in ledger.Undelivered())
            {
                try
                {
                    await delivery.Send(id, stoppingToken);
                }
                catch (Exception ex) when (ex is HttpRequestException ||
                    ex is OperationCanceledException && !stoppingToken.IsCancellationRequested)
                {
                    logger.LogWarning(ex, "Payment confirmation {PaymentId} is still pending", id);
                }
            }
        }
    }
}
