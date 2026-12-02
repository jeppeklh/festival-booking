namespace BookingService;

public sealed class ReservationSaga(ReservationStore store, IHttpClientFactory clients)
{
    public async Task<Reservation?> ConfirmPayment(Guid id, Guid paymentId, CancellationToken ct)
    {
        var reservation = store.ApplyPayment(id, paymentId);
        if (reservation is not { State: ReservationState.RefundPending } || reservation.PaymentId != paymentId)
            return reservation;

        // A redelivered confirmation resumes the pending refund with the same payment ID.
        using var client = clients.CreateClient("PaymentService");
        using var response = await client.PutAsJsonAsync($"payments/{paymentId}/refund", new { reservationId = id }, ct);
        response.EnsureSuccessStatusCode();
        store.CompleteRefund(id, paymentId);
        return store.Get(id);
    }
}
