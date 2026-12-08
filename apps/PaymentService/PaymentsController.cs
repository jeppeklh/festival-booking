using Microsoft.AspNetCore.Mvc;

namespace PaymentService;

public sealed record ReservationReference(Guid ReservationId);

[ApiController]
[Route("payments")]
public sealed class PaymentsController(PaymentLedger ledger) : ControllerBase
{
    [HttpPost]
    public ActionResult<Payment> Charge(ReservationReference reference)
    {
        if (reference.ReservationId == Guid.Empty) return BadRequest();
        var payment = ledger.Charge(reference.ReservationId);
        return CreatedAtAction(nameof(Get), new { id = payment.Id }, payment);
    }

    [HttpGet("{id:guid}")]
    public ActionResult<Payment> Get(Guid id) => ledger.Get(id) is { } payment ? Ok(payment) : NotFound();

    [HttpPut("{id:guid}/refund")]
    public ActionResult<Payment> Refund(Guid id, ReservationReference reference)
    {
        var payment = ledger.Refund(id, reference.ReservationId);
        if (payment is null) return NotFound();
        return payment.ReservationId == reference.ReservationId ? Ok(payment) : Conflict();
    }
}
