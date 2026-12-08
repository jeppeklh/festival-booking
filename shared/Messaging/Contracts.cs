namespace Festival.Messaging;

public abstract record PaymentMessage(Guid ReservationId, Guid PaymentId);
public sealed record PaymentSucceeded(Guid ReservationId, Guid PaymentId) : PaymentMessage(ReservationId, PaymentId);
public sealed record RefundPayment(Guid ReservationId, Guid PaymentId) : PaymentMessage(ReservationId, PaymentId);
public sealed record PaymentRefunded(Guid ReservationId, Guid PaymentId) : PaymentMessage(ReservationId, PaymentId);
