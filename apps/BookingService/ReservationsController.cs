using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;

namespace BookingService;

public sealed record ReserveRequest(Guid ReservationId, [Required, StringLength(100)] string Customer);

[ApiController]
[Route("reservations")]
public sealed class ReservationsController(ReservationStore store) : ControllerBase
{
    [HttpPost]
    public ActionResult<Reservation> Reserve(ReserveRequest request)
    {
        if (request.ReservationId == Guid.Empty || string.IsNullOrWhiteSpace(request.Customer))
            return BadRequest();
        var reservation = store.Reserve(request.ReservationId, request.Customer.Trim());
        if (reservation is null) return Conflict();
        return CreatedAtAction(nameof(Get), new { id = reservation.Id }, reservation);
    }

    [HttpGet("{id:guid}")]
    public ActionResult<Reservation> Get(Guid id) => store.Get(id) is { } result ? Ok(result) : NotFound();
}
