using BookingService.Contracts;
using BookingService.Persistence;
using BookingService.Persistence.Entities;

namespace BookingService.Services;

public sealed class ReservationService(ReservationRepository repository, TimeProvider clock, ReservationPolicy policy)
{
    private const int LastTicket = 2;

    public ReservationResponse? Get(Guid id) => AtCurrentTime(_ =>
    {
        var reservation = repository.Find(id);
        return reservation is { Ticket: >= LastTicket } ? Response(reservation) : null;
    });

    public ReservationResponse? Reserve(Guid id, string customer) => AtCurrentTime(now =>
    {
        var existing = repository.Find(id);
        if (existing is not null)
            return existing.Ticket == LastTicket && existing.Customer == customer ? Response(existing) : null;
        if (repository.IsHeld(LastTicket)) return null;

        return Create(id, customer, LastTicket, now);
    });

    public ReservationResponse ReserveDemo() => AtCurrentTime(now =>
    {
        // Allocate a separate ticket under the same write lock as the insert.
        var ticket = Math.Max(LastTicket, repository.HighestTicket()) + 1;
        return Create(Guid.NewGuid(), "Demo", ticket, now);
    });

    private ReservationResponse Create(Guid id, string customer, int ticket, DateTimeOffset now)
    {
        var deadline = now.AddMinutes(5);
        var reservation = new Reservation
        {
            Id = id, Customer = customer, Ticket = ticket,
            State = ReservationState.AwaitingPayment, Deadline = deadline,
            ReleaseAt = deadline.AddMinutes(policy.GraceMinutes)
        };
        repository.Add(reservation);
        return Response(reservation);
    }

    public bool ApplyPayment(Guid reservationId, Guid paymentId) => AtCurrentTime(_ =>
    {
        var reservation = repository.Find(reservationId);
        if (reservation is not { Ticket: >= LastTicket }) return false;

        if (reservation.State is ReservationState.AwaitingPayment or ReservationState.Expired &&
            !repository.HasPayment(paymentId))
        {
            reservation.PaymentId = paymentId;
            reservation.State = reservation.State == ReservationState.AwaitingPayment
                ? ReservationState.Confirmed : ReservationState.RefundPending;
        }

        if (reservation.PaymentId != paymentId) return false;
        if (reservation.State == ReservationState.RefundPending)
            repository.EnqueueRefund(reservationId, paymentId);
        return true;
    });

    public bool CompleteRefund(Guid id, Guid paymentId) => repository.InWriteTransaction(() =>
    {
        var reservation = repository.Find(id);
        if (reservation?.PaymentId != paymentId ||
            reservation.State is not (ReservationState.RefundPending or ReservationState.Refunded)) return false;
        reservation.State = ReservationState.Refunded;
        return true;
    });

    private T AtCurrentTime<T>(Func<DateTimeOffset, T> operation) => repository.InWriteTransaction(() =>
    {
        // The existing HTTP contract and database both use millisecond precision.
        var now = DateTimeOffset.FromUnixTimeMilliseconds(clock.GetUtcNow().ToUnixTimeMilliseconds());
        repository.ExpireDue(now);
        return operation(now);
    });

    private static ReservationResponse Response(Reservation r) =>
        new(r.Id, r.Customer, r.State, r.Deadline, r.ReleaseAt, r.PaymentId);
}

public sealed record ReservationPolicy
{
    public int GraceMinutes { get; }

    public ReservationPolicy(int graceMinutes)
    {
        if (graceMinutes is not (0 or 2))
            throw new ArgumentOutOfRangeException(nameof(graceMinutes), "GraceMinutes must be 0 or 2.");
        GraceMinutes = graceMinutes;
    }
}
