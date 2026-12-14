using Festival.Messaging;
using PaymentService.Contracts;
using PaymentService.Persistence;
using PaymentService.Persistence.Entities;

namespace PaymentService.Services;

public sealed class PaymentProcessingService(PaymentRepository repository)
{
    private const int TicketPriceOre = 50000;

    public PaymentResponse Charge(Guid reservationId) => repository.InWriteTransaction(() =>
    {
        var existing = repository.FindByReservation(reservationId);
        if (existing is not null) return Response(existing);

        var payment = new Payment { Id = Guid.NewGuid(), ReservationId = reservationId, AmountOre = TicketPriceOre };
        repository.Add(payment);
        return Response(payment);
    });

    public PaymentResponse? Get(Guid id) => repository.Find(id) is { } payment ? Response(payment) : null;

    public bool Refund(RefundPayment command) => repository.InWriteTransaction(() =>
    {
        var payment = repository.Find(command.PaymentId);
        if (payment is null || payment.ReservationId != command.ReservationId) return false;

        if (payment.Refund is null)
            repository.Add(new Refund { PaymentId = payment.Id, AmountOre = payment.AmountOre });
        repository.EnqueueRefund(payment.ReservationId, payment.Id);
        return true;
    });

    private static PaymentResponse Response(Payment payment) => new(payment.Id, payment.ReservationId,
        payment.AmountOre, payment.Refund is null ? 0 : 1, payment.ConfirmationDispatched);
}
