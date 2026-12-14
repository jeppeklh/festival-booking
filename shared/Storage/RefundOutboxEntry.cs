namespace Festival.Storage;

public sealed class RefundOutboxEntry
{
    public Guid PaymentId { get; init; }
    public Guid ReservationId { get; init; }
    public bool Dispatched { get; set; }
}
