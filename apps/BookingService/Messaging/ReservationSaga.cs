using BookingService.Services;
using Festival.Messaging;

namespace BookingService.Messaging;

public sealed class ReservationSaga(ReservationService reservations)
{
    public bool Handle(PaymentSucceeded message) =>
        reservations.ApplyPayment(message.ReservationId, message.PaymentId);

    public bool Handle(PaymentRefunded message) =>
        reservations.CompleteRefund(message.ReservationId, message.PaymentId);
}
