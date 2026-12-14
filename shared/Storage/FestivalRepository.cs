using Microsoft.EntityFrameworkCore;

namespace Festival.Storage;

public abstract class FestivalRepository(FestivalDbContext db)
{
    public T InWriteTransaction<T>(Func<T> operation)
    {
        // SQLite acquires its writer lock before the service reads the clock or the current owner.
        using var transaction = db.Database.BeginTransaction(System.Data.IsolationLevel.Serializable);
        try
        {
            var result = operation();
            db.SaveChanges();
            transaction.Commit();
            return result;
        }
        finally
        {
            // Later operations in this scope must see expiry and dispatch updates made directly in SQLite.
            db.ChangeTracker.Clear();
        }
    }

    public void EnqueueRefund(Guid reservationId, Guid paymentId)
    {
        if (!db.RefundOutbox.Any(x => x.PaymentId == paymentId))
            db.RefundOutbox.Add(new() { ReservationId = reservationId, PaymentId = paymentId });
    }

    protected List<RefundOutboxEntry> PendingRefundBatch() =>
        db.RefundOutbox.FromSqlRaw("""
            SELECT * FROM refund_outbox WHERE dispatched = 0 ORDER BY rowid LIMIT 100
            """).AsNoTracking().ToList();

    public void MarkRefundDispatched(Guid paymentId) =>
        db.RefundOutbox.Where(x => x.PaymentId == paymentId)
            .ExecuteUpdate(update => update.SetProperty(x => x.Dispatched, true));
}
