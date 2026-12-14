namespace PaymentService.Persistence.Entities;

public sealed class Payment
{
    public Guid Id { get; init; }
    public Guid ReservationId { get; init; }
    public int AmountOre { get; init; }
    public bool ConfirmationDispatched { get; set; }
    public Refund? Refund { get; set; }
}
