# Observerede resultater

I hovedforløbet blev første reservation oprettet kl. 12.00 og den simulerede betaling registreret kl. 12.04. Den nye køber forsøgte én gang kl. 12.05.30 og betalte straks ved succes. Hver række starter med én tidligere solgt billet og én ledig. Betalingsbekræftelsen blev leveret to gange i alle fire kørsler.

| Frigivelse | Første svar | Første kundes status ved næste købers forsøg → under refundering → til sidst | Ny købers reservation | Sidste billet | Fuld refundering af første betaling |
| --- | --- | --- | --- | --- | --- |
| 12.05 | 12.06 | Expired → RefundPending → Refunded | 201, købet bekræftet | Ny køber | 1 |
| 12.07 | 12.06 | AwaitingPayment → Confirmed | 409, optaget | Reservationsindehaver | 0 |
| 12.05 | 12.08 | Expired → RefundPending → Refunded | 201, købet bekræftet | Ny køber | 1 |
| 12.07 | 12.08 | AwaitingPayment → RefundPending → Refunded | 409, optaget | Ledig | 1 |

Sidste række blev kontrolleret med et nyt reservationsforsøg efter aflæsning af sluttilstanden. Det lykkedes. Antallet af tilbagebetalinger kommer fra faktiske rækker i PaymentServices refunderingstabel. Kundestatus blev læst gennem BookingServices API.

## Kontrolforsøg

- Ved rettidig betaling fik reservationsindehaveren billetten under begge regler. Gentaget træk for samme reservation gav samme betalings-ID. En gentaget bekræftelse efter fristen ændrede ikke købet.
- Ved to konkurrerende forespørgsler blev én accepteret og én afvist. Kun den accepterede reservation kunne efterfølgende læses.
- Ét sekund før den gældende frist var pladsen optaget. Præcis ved fristen kunne en ny køber reservere. Mens svaret manglede, viste booking udløb, og betaling havde registreret nul refunderinger.
- Ved tab af kvitteringen for en gennemført refundering viste booking `RefundPending`, mens betaling allerede havde én tilbagebetaling. Genlevering af bekræftelsen afsluttede sagaen. En yderligere refusionsanmodning efterlod stadig kun én tilbagebetaling.
- Ved almindelig, automatisk levering mellem to lokale Kestrel-servere endte købet i `Confirmed`. De kontrollerede fejlforløb brugte de samme controllere i ASP.NET Core TestServer og særskilte SQLite-filer.

**11 beståede testtilfælde.** Se [scenarietestene](../tests/FestivalBooking.Tests/ReservationSagaTests.cs), [testen over lokale HTTP-servere](../tests/FestivalBooking.Tests/LiveApiTests.cs) og [kørekommandoen](../README.md). De valgte tidspunkter isolerer konsekvensen af udløbsreglen. De måler ikke en virkelig betalingsudbyders svartider eller sandsynligheden for, at en afvist køber vender tilbage.
