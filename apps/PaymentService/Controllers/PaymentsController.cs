using Microsoft.AspNetCore.Mvc;
using PaymentService.Contracts;
using PaymentService.Services;

namespace PaymentService.Controllers;

[ApiController]
[Route("payments")]
public sealed class PaymentsController(PaymentProcessingService service) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType<PaymentResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public ActionResult<PaymentResponse> Charge(ChargeRequest request)
    {
        if (request.ReservationId == Guid.Empty) return BadRequest();
        var payment = service.Charge(request.ReservationId);
        return CreatedAtAction(nameof(Get), new { id = payment.Id }, payment);
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType<PaymentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<PaymentResponse> Get(Guid id) => service.Get(id) is { } payment ? Ok(payment) : NotFound();
}
