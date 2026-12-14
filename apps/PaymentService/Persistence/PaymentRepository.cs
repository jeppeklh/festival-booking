using Festival.Messaging;
using Festival.Storage;
using Microsoft.EntityFrameworkCore;
using PaymentService.Persistence.Entities;

namespace PaymentService.Persistence;

public sealed class PaymentRepository(PaymentDbContext db) : FestivalRepository(db)
{
    public Payment? Find(Guid id) =>
        db.Payments.AsNoTracking().Include(p => p.Refund).SingleOrDefault(p => p.Id == id);

    public Payment? FindByReservation(Guid reservationId) =>
        db.Payments.AsNoTracking().Include(p => p.Refund).SingleOrDefault(p => p.ReservationId == reservationId);

    public void Add(Payment payment) => db.Payments.Add(payment);

    public void Add(Refund refund) => db.Refunds.Add(refund);

    public List<PaymentSucceeded> PendingConfirmations() =>
        db.Payments.FromSqlRaw("""
            SELECT * FROM payments WHERE delivered = 0 ORDER BY rowid LIMIT 100
            """).AsNoTracking().ToList().Select(p => new PaymentSucceeded(p.ReservationId, p.Id)).ToList();

    public void MarkConfirmationDispatched(Guid id) =>
        db.Payments.Where(p => p.Id == id)
            .ExecuteUpdate(update => update.SetProperty(p => p.ConfirmationDispatched, true));

    public List<PaymentRefunded> PendingRefundEvents() =>
        PendingRefundBatch().Select(x => new PaymentRefunded(x.ReservationId, x.PaymentId)).ToList();
}
