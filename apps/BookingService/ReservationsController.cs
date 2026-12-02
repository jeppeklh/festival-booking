using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;

namespace BookingService;

public sealed record ReserveRequest(Guid ReservationId, [Required, StringLength(100)] string Customer);
public sealed record PaymentConfirmation(Guid PaymentId);

[ApiController]
[Route("reservations")]
public sealed class ReservationsController(ReservationStore store, ReservationSaga saga) : ControllerBase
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

    [HttpPost("{id:guid}/payment-confirmations")]
    public async Task<ActionResult<Reservation>> Confirm(Guid id, PaymentConfirmation request, CancellationToken ct)
    {
        if (request.PaymentId == Guid.Empty) return BadRequest();
        Reservation? result;
        try
        {
            result = await saga.ConfirmPayment(id, request.PaymentId, ct);
        }
        catch (HttpRequestException)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
        if (result is null) return NotFound();
        return result.PaymentId == request.PaymentId ? Ok(result) : Conflict();
    }
}
