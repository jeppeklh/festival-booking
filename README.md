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

## Start demoen

Kør kommandoen fra projektets rod med Docker og Compose installeret:

```sh
docker compose up --build -d
```

| Service | Lokal adresse | Formål |
| --- | --- | --- |
| BookingService | `http://localhost:5181` | Reservér billetten og læs kundens status |
| PaymentService | `http://localhost:5182` | Betal og se, om betalingen er refunderet |
| RabbitMQ | [Management](http://localhost:15672) | Se beskederne i køerne. Log ind med `festival` som både brugernavn og adgangskode |

Som standard frigiver booking pladsen efter fem minutter. Start demoen med `GraceMinutes=2 docker compose up --build -d` for at give to minutter ekstra ved nye reservationer.

Stop demoen med `docker compose down`. De to SQLite-databaser og RabbitMQ har hver sit navngivne volume, så køb og ventende beskeder bevares til næste start.

<details>
<summary>Kør API’erne lokalt under udvikling</summary>

Med .NET 10 SDK kan du starte RabbitMQ med `docker compose up -d rabbitmq` og køre de to API’er i hver sin terminal:

```sh
dotnet run --project apps/BookingService
dotnet run --project apps/PaymentService
```

Stop først eventuelle Compose-udgaver af API’erne med `docker compose stop booking payment`, så port 5181 og 5182 er ledige.

</details>

## Kør testene

Testene kræver .NET 10 SDK og Docker.

```sh
dotnet test FestivalBooking.slnx
```

Testcontainers starter selv en isoleret RabbitMQ-container. Hvert forsøg får sin egen kø og friske databaser.

<details>
<summary>Se en betalingsbekræftelse vente i RabbitMQ</summary>

1. Reservér pladsen med `POST /reservations` hos booking. Send fx `{"reservationId":"3720601f-71e2-4595-9f48-76321bb19ee3","customer":"Køber 1"}`. Brug en ledig plads og et nyt reservations-ID ved et nyt forsøg.
2. Stop booking med `docker compose stop booking`. Kald `POST /payments` hos betaling med samme `reservationId`. Svaret indeholder betalingens `id`.
3. Læs `GET /payments/{id}` hos betaling. Når `confirmationDispatched` er sand, har brokeren kvitteret. I [RabbitMQ Management](http://127.0.0.1:15672) viser køen `festival.booking.payment-succeeded` nu en ventende besked. Brugernavn og adgangskode er begge `festival` i dette lokale eksempel.
4. Genskab booking med `docker compose up -d --no-deps --force-recreate booking`. Den nye container åbner samme reservationsdatabase. Læs `GET /reservations/{reservationId}`. Før frigivelsesfristen bliver status `Confirmed`. Efter fristen refunderes betalingen, og status ender på `Refunded`. Feltet `refundCount` hos PaymentService viser antallet af simulerede tilbagebetalinger.

</details>
