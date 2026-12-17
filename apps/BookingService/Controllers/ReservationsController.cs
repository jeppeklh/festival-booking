using BookingService.Contracts;
using BookingService.Services;
using Microsoft.AspNetCore.Mvc;

namespace BookingService.Controllers;

[ApiController]
[Route("reservations")]
public sealed class ReservationsController(ReservationService service) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType<ReservationResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public ActionResult<ReservationResponse> Reserve(ReserveRequest request)
    {
        if (request.ReservationId == Guid.Empty || string.IsNullOrWhiteSpace(request.Customer))
            return BadRequest();
        var reservation = service.Reserve(request.ReservationId, request.Customer.Trim());
        if (reservation is null) return Conflict();
        return CreatedAtAction(nameof(Get), new { id = reservation.Id }, reservation);
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType<ReservationResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<ReservationResponse> Get(Guid id) => service.Get(id) is { } result ? Ok(result) : NotFound();
}
