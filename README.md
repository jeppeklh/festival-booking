# FestivalBooking

En kunde reserverer den sidste festivalbillet og betaler inden for fem minutter. Da fristen udløber, har BookingService endnu ikke modtaget betalingsbekræftelsen fra PaymentService. Kort efter forsøger en anden kunde at reservere billetten.

BookingService kan frigive billetten ved fristens udløb eller forlænge reservationen med to minutter. Hvis den første kunde mister billetten, betaler PaymentService pengene tilbage.

[Arkitektur](docs/arkitektur.md) · [Testresultater](docs/resultater.md) · [BookingService](apps/BookingService/) · [PaymentService](apps/PaymentService/) · [Integrationstests](tests/FestivalBooking.Tests/)

## Automatisk demo

Demoen starter sit eget miljø, reserverer en billet og betaler for den. Kræver Python 3 og Docker Compose 2.24.4 eller nyere.

```sh
python3 demo.py
```

Åbn RabbitMQ-linket i terminalen. Tryk Enter i terminalen for at starte BookingService igen og se resultatet.

## Book selv i Swagger UI

```sh
docker compose up --build -d
```

| Service | Adresse |
| --- | --- |
| BookingService | [http://localhost:5181/swagger](http://localhost:5181/swagger) |
| PaymentService | [http://localhost:5182/swagger](http://localhost:5182/swagger) |
| RabbitMQ Management | [http://localhost:15672](http://localhost:15672) |

1. **Reservér** i BookingService med `POST /reservations`. Brug et nyt UUID som `reservationId`. Vent på `201 Created`.
2. **Betal** i PaymentService med `POST /payments` og samme `reservationId`.
3. **Se billetten** i BookingService med `GET /reservations/{id}` og reservationens ID.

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
