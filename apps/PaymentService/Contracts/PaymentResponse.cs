namespace PaymentService.Contracts;

public sealed record PaymentResponse(Guid Id, Guid ReservationId, int AmountOre, int RefundCount, bool ConfirmationDispatched);
