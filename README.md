# FestivalBooking

FestivalBooking håndterer reservation og betaling af festivalbilletter. [BookingService](apps/BookingService) tildeler billetterne, og [PaymentService](apps/PaymentService) registrerer betalinger og refunderinger.

[Arkitektur](docs/arkitektur.md) · [Testresultater](docs/resultater.md) · [Integrationstest](tests/FestivalBooking.Tests/ReservationSagaTests.cs)

## Når betalingsbekræftelsen kommer for sent

En kunde betaler for den sidste billet inden fristen. Da en ny køber forsøger at reservere den, er fristen udløbet, og BookingService venter stadig på betalingsbekræftelsen. Tabellen viser, hvem der får billetten, når den nye køber kun forsøger én gang.

| Betalingsbekræftelsen kommer | Frigiv billetten ved fristen | Hold billetten i to minutter mere |
| --- | --- | --- |
| Ét minut efter fristen | Den nye køber | Den første kunde |
| Tre minutter efter fristen | Den nye køber | Billetten forbliver ledig |

Hvis den første kunde mister billetten, refunderer PaymentService beløbet.

## Start begge services

Projektet kræver .NET 10 SDK.

| Service | Kommando |
| --- | --- |
| BookingService | `dotnet run --project apps/BookingService` |
| PaymentService | `dotnet run --project apps/PaymentService` |

## Kør testene

```sh
dotnet test FestivalBooking.slnx
```
