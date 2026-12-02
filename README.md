# FestivalBooking

BookingService reserverer den sidste festivalbillet. PaymentService registrerer en simuleret betaling og giver booking besked over HTTP. De to services kan startes hver for sig og ejer hver sin SQLite-fil, henholdsvis `BookingDatabase.db` og `PaymentDatabase.db`. Casen hedder *De sidste festivalbilletter* i synopsen.

## Kør eksamenscasen

Kør fra repositoryets rod med .NET 10 SDK. Testene starter begge API’er og bruger friske midlertidige databaser. De fire hovedkørsler skriver kundestatus, billetejer og antal faktiske refunderinger i outputtet.

```sh
dotnet test FestivalBooking.slnx --logger "console;verbosity=detailed"
```

[Observerede resultater](docs/resultater.md) · [Arkitektur og beslutningsgrundlag](docs/arkitektur.md)

## Start services separat

Brug hver sin terminal fra repositoryets rod.

```sh
dotnet run --project apps/BookingService
```

```sh
dotnet run --project apps/PaymentService
```

Booking lytter som standard på `127.0.0.1:5181`, betaling på `127.0.0.1:5182`. Begge bruger et lokalt, betroet demomiljø. Et træk og en refundering er posteringer i PaymentServices register. Når købet er registreret, leverer en baggrundsopgave betalingsbekræftelsen.

Ved første start er én af to billetter allerede solgt. Eksemplet køber den sidste ledige. Brug samme reservations-ID i begge kald, og hent status igen efter betalingsbekræftelsen.

```sh
curl -sS -X POST http://127.0.0.1:5181/reservations -H 'Content-Type: application/json' -d '{"reservationId":"558fa1de-db8d-4c7a-bb44-fa19da7ceca0","customer":"Reservationsindehaver"}'
curl -sS -X POST http://127.0.0.1:5182/payments -H 'Content-Type: application/json' -d '{"reservationId":"558fa1de-db8d-4c7a-bb44-fa19da7ceca0"}'
curl -sS http://127.0.0.1:5181/reservations/558fa1de-db8d-4c7a-bb44-fa19da7ceca0
```

`GraceMinutes=0` frigiver ved femminuttersfristen. `GraceMinutes=2` giver to ekstra minutter. Booking gemmer begge frister ved reservationen. Stien kan vælges med `DatabasePath`. Har du kørt en tidligere lokal udgave, kan du fortsætte med dens eksisterende fil ved at sætte `DatabasePath` til filens fulde sti. Sæt `AutomaticDelivery=false` hos PaymentService for selv at levere eller gentage en registreret betalingsbekræftelse med `POST /payments/{paymentId}/confirmations`. Scenarietestene bruger et styret ur, så hele sammenligningen kan gentages på sekunder.
