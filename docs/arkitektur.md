# Arkitektur

[BookingService](../apps/BookingService/Services/ReservationService.cs) afgør, hvem der får billetten. [PaymentService](../apps/PaymentService/Services/PaymentProcessingService.cs) håndterer betalinger og tilbagebetalinger.

Begge API’er er bygget med ASP.NET Core og har hver sin SQLite-database. Betalingerne er simulerede.

```mermaid
flowchart TB
    C[Klient] -->|"Reservation og status [HTTP]"| B[BookingService]
    C -->|"Betaling [HTTP]"| P[PaymentService]
    B --> BD[(BookingDatabase)]
    B <-->|AMQP| Q((RabbitMQ))
    P <-->|AMQP| Q
    P --> PD[(PaymentDatabase)]
```

## Reservationssagaen

BookingService [orkestrerer købet](../apps/BookingService/Messaging/ReservationSaga.cs). Det afgørende er, om reservationen stadig gælder, når BookingService behandler betalingsbekræftelsen.

| Besked via RabbitMQ | Modtager | Handling |
| --- | --- | --- |
| `PaymentSucceeded` | BookingService | Bekræfter billetten eller anmoder om tilbagebetaling, hvis reservationen er udløbet. |
| `RefundPayment` | PaymentService | Betaler beløbet tilbage og sender `PaymentRefunded`. |
| `PaymentRefunded` | BookingService | Ændrer reservationens status til `Refunded`. |

## Konsistens og genlevering

Et [partielt unikt indeks](../apps/BookingService/Persistence/BookingDbContext.cs) i BookingDatabase tillader højst én aktiv eller bekræftet reservation pr. billet.

Begge services bruger en **transactional outbox**. Når en betaling skal tilbagebetales, gemmer BookingService status `RefundPending` og kommandoen `RefundPayment` i samme lokale transaktion. En [publisher](../shared/Messaging/OutboxPublisher.cs) markerer først beskeden som sendt, når RabbitMQ har kvitteret.

Tilbagebetalingen er **idempotent**. PaymentService bruger betalings-ID’et til at sikre, at kunden kun får pengene tilbage én gang, selv om RabbitMQ leverer kommandoen flere gange.

[Testresultater](resultater.md) · [Beskedkontrakter](../shared/Messaging/Contracts.cs) · [README](../README.md)
