# FestivalBooking

En kunde reserverer den sidste festivalbillet og betaler inden for fem minutter. Da fristen udløber, har BookingService endnu ikke modtaget betalingsbekræftelsen fra PaymentService. Kort efter forsøger en anden kunde at reservere billetten.

BookingService kan frigive billetten ved fristens udløb eller forlænge reservationen med to minutter. Hvis den første kunde mister billetten, betaler PaymentService pengene tilbage.

[Arkitektur](docs/arkitektur.md) · [Testresultater](docs/resultater.md) · [BookingService](apps/BookingService/) · [PaymentService](apps/PaymentService/) · [Integrationstests](tests/FestivalBooking.Tests/)

## Start projektet

```sh
docker compose up --build -d
```

| Service | Adresse |
| --- | --- |
| BookingService | `http://localhost:5181` |
| PaymentService | `http://localhost:5182` |
| RabbitMQ Management | [http://localhost:15672](http://localhost:15672) |

RabbitMQ bruger `festival` som både brugernavn og adgangskode.

Som standard frigiver BookingService billetten efter fem minutter. Med denne kommando gælder nye reservationer i syv minutter.

```sh
GraceMinutes=2 docker compose up --build -d
```

Stop projektet med `docker compose down`.

## Kør testene

Testene kræver .NET 10 SDK og Docker. De starter selv RabbitMQ.

```sh
dotnet test FestivalBooking.slnx
```
