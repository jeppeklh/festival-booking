using Festival.Messaging;

namespace BookingService;

public sealed class ReservationSaga(ReservationStore store)
{
    public bool Handle(PaymentSucceeded message) =>
        store.ApplyPayment(message.ReservationId, message.PaymentId)?.PaymentId == message.PaymentId;

    public bool Handle(PaymentRefunded message) =>
        store.CompleteRefund(message.ReservationId, message.PaymentId);
}
