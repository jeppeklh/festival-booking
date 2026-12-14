namespace BookingService.Persistence.Entities;

public sealed class Reservation
{
    public Guid Id { get; init; }
    public required string Customer { get; init; }
    public int Ticket { get; init; }
    public ReservationState State { get; set; }
    public DateTimeOffset Deadline { get; init; }
    public DateTimeOffset ReleaseAt { get; init; }
    public Guid? PaymentId { get; set; }
}
