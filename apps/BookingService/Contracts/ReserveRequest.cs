using System.ComponentModel.DataAnnotations;

namespace BookingService.Contracts;

public sealed record ReserveRequest(Guid ReservationId, [Required, StringLength(100)] string Customer);
