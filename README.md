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
| BookingService · Swagger UI | [localhost:5181/swagger](http://localhost:5181/swagger) |
| PaymentService · Swagger UI | [localhost:5182/swagger](http://localhost:5182/swagger) |
| RabbitMQ Management | [localhost:15672](http://localhost:15672) |

RabbitMQ bruger `festival` som både brugernavn og adgangskode.

`GraceMinutes=2 docker compose up -d` forlænger nye reservationer fra fem til syv minutter.

Stop projektet med `docker compose down`.

## Demo

```sh
python3 demo.py
```

Demoen reserverer fem demobilletter og sætter hele BookingService på pause i ti sekunder, mens kunderne betaler. Følg **Ready** og **Unacked** i [RabbitMQ](http://localhost:15672/#/queues/%2F/festival.booking.payment-succeeded), indtil BookingService igen behandler betalingsbekræftelserne.

Forløbet gentages, indtil du trykker `Ctrl+C`.

## Kør testene

Testene kræver .NET 10 SDK og Docker. De starter selv RabbitMQ.

```sh
dotnet test FestivalBooking.slnx
```
