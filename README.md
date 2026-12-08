# FestivalBooking

FestivalBooking håndterer reservation og betaling af festivalbilletter. [BookingService](apps/BookingService) tildeler billetterne, og [PaymentService](apps/PaymentService) registrerer betalinger og refunderinger.

[Arkitektur](docs/arkitektur.md) · [Testresultater](docs/resultater.md) · [Integrationstest](tests/FestivalBooking.Tests/ReservationSagaTests.cs)

## Når betalingsbekræftelsen kommer for sent

En kunde betaler for den sidste billet inden fristen. Da en ny køber forsøger at reservere den, er fristen udløbet, og BookingService venter stadig på betalingsbekræftelsen. Tabellen viser, hvem der får billetten, når den nye køber kun forsøger én gang.

| Betalingsbekræftelsen kommer | Frigiv billetten ved fristen | Hold billetten i to minutter mere |
| --- | --- | --- |
| Ét minut efter fristen | Den nye køber | Den første kunde |
| Tre minutter efter fristen | Den nye køber | Billetten forbliver ledig |

Hvis den første kunde mister billetten, refunderer PaymentService beløbet. Kunden får straks svar fra PaymentService på sit HTTP-kald, når betalingen er registreret. Booking får besked gennem RabbitMQ. Ved udløb sender booking kommandoen `RefundPayment` og kan behandle næste køb. Den første kunde ser `RefundPending`, indtil betaling meddeler `PaymentRefunded`.

## Start begge services

Projektet kræver .NET 10 SDK og Docker med Compose. Start RabbitMQ, og kør derefter hver service fra projektets rod i sin egen terminal.

| Service | Kommando |
| --- | --- |
| RabbitMQ | `docker compose up -d rabbitmq` |
| BookingService | `dotnet run --project apps/BookingService` |
| PaymentService | `dotnet run --project apps/PaymentService` |

Booking bruger port 5181, betaling port 5182 og RabbitMQ port 5672. Standardfristen er fem minutter. Start booking med `GraceMinutes=2 dotnet run --project apps/BookingService` for at afprøve reglen med to ekstra minutter.

## Kør testene

```sh
dotnet test FestivalBooking.slnx
```

Testcontainers starter en isoleret RabbitMQ-container. Hvert forsøg får sin egen kø og friske databaser.

<details>
<summary>Se en betalingsbekræftelse vente i RabbitMQ</summary>

1. Reservér pladsen med `POST /reservations` hos booking. Send fx `{"reservationId":"3720601f-71e2-4595-9f48-76321bb19ee3","customer":"Køber 1"}`. Brug en ledig plads og et nyt reservations-ID ved et nyt forsøg.
2. Stop BookingService. Kald `POST /payments` hos betaling med samme `reservationId`. Svaret indeholder betalingens `id`.
3. Læs `GET /payments/{id}` hos betaling. Når `confirmationDispatched` er sand, har brokeren kvitteret. I [RabbitMQ Management](http://127.0.0.1:15672) viser køen `festival.booking.payment-succeeded` nu en ventende besked. Brugernavn og adgangskode er begge `festival` i dette lokale eksempel.
4. Start BookingService med den samme database. Læs `GET /reservations/{reservationId}`. Før frigivelsesfristen bliver status `Confirmed`. Efter fristen refunderes betalingen, og status ender på `Refunded`. Feltet `refundCount` hos PaymentService viser antallet af simulerede tilbagebetalinger.

Stop brokeren med `docker compose down`. Det navngivne datavolumen bevarer køen.

Begge services kan bruge en anden broker via `RabbitMQ__Uri`.

</details>
