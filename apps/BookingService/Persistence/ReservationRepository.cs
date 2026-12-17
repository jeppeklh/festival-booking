using BookingService.Persistence.Entities;
using Festival.Messaging;
using Festival.Storage;
using Microsoft.EntityFrameworkCore;

namespace BookingService.Persistence;

public sealed class ReservationRepository(BookingDbContext db) : FestivalRepository(db)
{
    public Reservation? Find(Guid id) => db.Reservations.SingleOrDefault(r => r.Id == id);

    public void Add(Reservation reservation) => db.Reservations.Add(reservation);

    public int HighestTicket() => db.Reservations.Max(r => (int?)r.Ticket) ?? 0;

    public bool IsHeld(int ticket) => db.Reservations.Any(r => r.Ticket == ticket &&
        (r.State == ReservationState.AwaitingPayment || r.State == ReservationState.Confirmed));

    public bool HasPayment(Guid paymentId) => db.Reservations.Any(r => r.PaymentId == paymentId);

    public void ExpireDue(DateTimeOffset now) =>
        db.Reservations.Where(r => r.State == ReservationState.AwaitingPayment && r.ReleaseAt <= now)
            .ExecuteUpdate(update => update.SetProperty(r => r.State, ReservationState.Expired));

    public List<RefundPayment> PendingRefunds() =>
        PendingRefundBatch().Select(x => new RefundPayment(x.ReservationId, x.PaymentId)).ToList();
}
