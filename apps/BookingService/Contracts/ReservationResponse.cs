namespace BookingService.Contracts;

public sealed record ReservationResponse(Guid Id, string Customer, ReservationState State,
    DateTimeOffset Deadline, DateTimeOffset ReleaseAt, Guid? PaymentId);
