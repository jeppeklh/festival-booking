# Testresultater

## Hvem fik billetten?

Den første kunde reserverede billetten kl. **12.00** og betalte kl. **12.04**. En ny køber forsøgte at reservere kl. **12.05.30** og købte billetten, hvis den var ledig.

| Betalingsbekræftelse behandlet | Udløb kl. 12.05 | Udløb kl. 12.07 |
| --- | --- | --- |
| Kl. 12.06 | Ny køber | Første kunde |
| Kl. 12.08 | Ny køber | Ingen |

Med den forlængede reservation fik den nye køber afslag kl. 12.05.30. Da bekræftelsen først kom kl. 12.08, var reservationen udløbet, og ingen af kunderne fik billetten.

I de tre tilfælde, hvor den første kunde ikke fik billetten, registrerede PaymentService én tilbagebetaling pr. køb.

## Tilbagebetaling og genlevering

PaymentService betalte beløbet tilbage. Kanalen lukkede, inden PaymentService nåede at kvittere, så RabbitMQ leverede `RefundPayment` igen.

| Situation | BookingService | Antal tilbagebetalinger |
| --- | --- | ---: |
| Før genlevering | `RefundPending` | 1 |
| Efter genlevering og `PaymentRefunded` | `Refunded` | 1 |

## Andre testforløb

- **Samtidige forsøg** gav én reservation og ét afslag.
- **Mens `RefundPayment` ventede i køen**, fik den nye køber sin billet bekræftet.
- **Ved fristens udløb** kunne en ny køber reservere billetten. Ét sekund før var den stadig optaget.
- **Mens BookingService var stoppet**, ventede én betalingsbekræftelse i RabbitMQ. Efter genstart kl. 12.06 fik den første kunde pengene tilbage én gang.

[ReservationSagaTests](../tests/FestivalBooking.Tests/ReservationSagaTests.cs) · [LiveApiTests](../tests/FestivalBooking.Tests/LiveApiTests.cs) · [Arkitektur](arkitektur.md) · [README](../README.md)
