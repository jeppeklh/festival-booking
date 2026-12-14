namespace PaymentService.Persistence.Entities;

public sealed class Refund
{
    public Guid PaymentId { get; init; }
    public int AmountOre { get; init; }
}
