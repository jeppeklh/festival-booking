# Forsøg med reservationssagaen

De 14 testtilfælde bestod med RabbitMQ i Testcontainers og SQLite pr. service. Hvert scenarie begynder med én solgt billet og én ledig plads. En tilbagebetaling er en post i PaymentServices simulerede betalingsregister.

## Rettidig betaling og forsinket bekræftelse

Den første kunde reserverede kl. 12.00 og betalte kl. 12.04. Den næste køber gjorde ét forsøg kl. 12.05.30 og betalte ved succes. I de fire [scenarietest](../tests/FestivalBooking.Tests/ReservationSagaTests.cs) styrede testen BookingServices ur og levering gennem RabbitMQ. Den første betalingshændelse blev publiceret og behandlet to gange.

| Frigivelse | Booking behandler første betaling | Første kundes slutstatus | Ny købers reservation | Sidste billet | Refunderinger af første betaling |
| --- | --- | --- | --- | --- | --- |
| 12.05 | 12.06 | Refunded | 201 | Ny køber | 1 |
| 12.07 | 12.06 | Confirmed | 409 | Første kunde | 0 |
| 12.05 | 12.08 | Refunded | 201 | Ny køber | 1 |
| 12.07 | 12.08 | Refunded | 409 | Ledig | 1 |

I sidste række fik en kontrolkunde lov at reservere pladsen bagefter. En forlængelse kan dermed både redde den første kundes køb og efterlade en usolgt billet. De faste klokkeslæt siger intet om hyppigheden i drift.

## Selve betalingen gennemføres efter udløb

Ved frigivelse kl. 12.05 reserverede og købte den nye kunde billetten kl. 12.05.30. Den første reservation viste `Expired`, inden den første kunde betalte kl. 12.06. Trods to leveringer af betalingshændelsen beholdt den nye køber sin bekræftede billet. Den første kunde endte i `Refunded` med én tilbagebetaling.

## Booking er stoppet, mens betaling publicerer

[LiveApiTests](../tests/FestivalBooking.Tests/LiveApiTests.cs) startede services på lokale HTTP-porte med deres rigtige workers. Efter reservationen stoppede testen BookingService. Kunden betalte, og PaymentService modtog brokerens publisher confirm. **Mens booking var stoppet, målte testen én ventende besked i RabbitMQ og nul refunderinger hos betaling.** Kl. 12.06 startede en ny BookingService med samme database. Den behandlede beskeden og viste `Refunded`. PaymentService registrerede én tilbagebetaling. I kontrolkørslen med booking online blev reservationen `Confirmed` med nul refunderinger.

## En anden køber får billetten, mens refunderingen venter

Den første kunde betalte kl. 12.04. Den nye køber reserverede og betalte kl. 12.05.30. Kl. 12.06 behandlede booking den første betaling og sendte `RefundPayment`. Testen lod kommandoen vente i RabbitMQ og leverede den nye købers betalingsbesked. Den nye køber stod nu i `Confirmed`. Den første stod i `RefundPending` med nul refusioner. Da betaling behandlede kommandoen, og booking modtog `PaymentRefunded`, endte den første reservation i `Refunded` med én tilbagebetaling.

## Genleveret kommando og dublet af slutbeskeden

Scenarietesten lod PaymentService gennemføre refunderingen og gemme `PaymentRefunded` i sin outbox. Den lukkede kanalen før ack af `RefundPayment`. Booking viste `RefundPending`, mens betalingsregistret allerede viste én refundering. Kommandoen kom igen med RabbitMQs `Redelivered`-flag. Booking modtog derefter `PaymentRefunded` og skiftede til `Refunded`. Testen publicerede også slutbeskeden igen. Antallet af tilbagebetalinger forblev én.

## Øvrige kontroller

- To konkurrerende reservationsforsøg gav én oprettelse og ét afslag.
- Ved modtagelse inden fristen blev billetten bekræftet under begge regler. En dublet efter fristen ændrede ikke udfaldet.
- Ét sekund før frigivelsen var pladsen optaget. Præcis ved frigivelsestidspunktet kunne en ny køber reservere. Mens betalingshændelsen manglede, viste booking `Expired`, og PaymentService havde nul refunderinger.

Kørslerne dækker en reservationstimeout, en afventende refusionskommando og genlevering før consumerens ack. Booking blev stoppet og genstartet kontrolleret. Et procesnedbrud mellem brokerens publisher confirm og PaymentServices databaseopdatering samt genstart af selve brokeren er ikke afprøvet.
