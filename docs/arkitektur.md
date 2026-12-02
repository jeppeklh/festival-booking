# Arkitektur for FestivalBooking

BookingService og PaymentService er to selvstændigt startbare, controllerbaserede ASP.NET Core Web API-projekter i én .NET 10-solution. Den første service ejer billetten, den anden ejer betalingen. Navnet PaymentService angiver forretningsansvaret. Selve pengetrækket og tilbagebetalingen er simuleret med posteringer til en lokal database.

## Containerdiagram

```mermaid
flowchart LR
    Customer[Køber eller scenarietest]
    subgraph FestivalBooking
        Booking[BookingService · ASP.NET Core Web API]
        Payments[PaymentService · ASP.NET Core Web API]
        Bdb[(BookingDatabase · SQLite)]
        Pdb[(PaymentDatabase · SQLite)]
    end
    Customer -->|HTTP · reservér og læs status| Booking
    Customer -->|HTTP · betal| Payments
    Payments -->|HTTP · betalingsbekræftelse| Booking
    Booking -->|HTTP · anmod om refundering| Payments
    Booking -->|lokal transaktion| Bdb
    Payments -->|lokal transaktion| Pdb
```

## Hvilke beslutninger ejer hver service?

| Beslutning | Ansvar og begrundelse | Konkret mekanisme |
| --- | --- | --- |
| Hvem har den sidste plads? | Booking ejer både fristen og tildelingen. Kun én kunde kan have en aktiv reservation eller en bekræftet billet på pladsen. | [ReservationStore](../apps/BookingService/ReservationStore.cs) udløber gamle reservationer og forsøger tildeling i samme SQLite-skrivetransaktion. Et unikt, filtreret indeks beskytter pladsen ved samtidige forsøg. |
| Hvilken frist gælder? | Den annoncerede frist er fem minutter. Booking gemmer den endelige frigivelsestid for hver reservation. | Fra og med frigivelsestiden udløber reservationen ved næste statusopslag, reservationsforsøg eller bekræftelse. Ingen køber afhænger af en periodisk oprydnings timing. |
| Hvad betyder et forsinket svar? | Booking orkestrerer. En aktiv reservation kan bekræftes. For en lukket reservation gemmes behovet for refundering før det eksterne kald. | Reservations-ID knytter svaret til det oprindelige køb. [ReservationSaga](../apps/BookingService/ReservationSaga.cs) beder om refundering med betalings-ID’et og afslutter først efter kvittering. |
| Er pengene tilbagebetalt? | PaymentService ejer både det oprindelige træk og kompensationen. Derfor måles den økonomiske effekt her. | [PaymentLedger](../apps/PaymentService/PaymentLedger.cs) registrerer ét træk pr. reservation, simuleret til 500 kr., og højst én fuld refundering pr. betalings-ID. Den unikke refusionspost er selve tilbagebetalingen i modellen. |

## Levering og genoptagelse

Betaling og leveringsstatus gemmes sammen hos PaymentService. En baggrundsopgave leverer ubekræftede betalingsposter som HTTP-beskeder. Først når booking svarer med succes, markeres beskeden leveret. Ved en midlertidig HTTP-fejl kan den samme bekræftelse derfor komme igen. Booking accepterer gentagelser for samme reservation og betalings-ID.

Et eksempel er en tabt kvittering efter en vellykket refundering. Booking viser da `RefundPending`, mens PaymentService allerede har tilbagebetalt beløbet. Næste levering af betalingsbekræftelsen gentager refusionsanmodningen. PaymentService genkender betalings-ID’et, og booking kan vise `Refunded`. [Scenarietesten](../tests/FestivalBooking.Tests/ReservationSagaTests.cs) kontrollerer begge services i dette mellemtrin. Genstart midt i dette forløb er ikke afprøvet.

## Hvilke alternativer blev overvejet?

- **Koreografi.** Betaling kunne reagere på en hændelse om reservationsudløb. Så skulle den sammenholde udløb og betaling for at beslutte, om en refundering er nødvendig. Med orkestrering kan udløbsreglen og årsagen til kundestatus findes hos booking. En stoppet koordinator forsinker til gengæld afklaringen.
- **RabbitMQ.** En broker er relevant, når transportens persistens, genlevering og acknowledgement skal undersøges. Et senere HTTP-kald er tilstrækkeligt til at adskille trækket fra bookings beslutning og placere leveringen præcist på begge sider af fristen.
- **Intern struktur.** Fra uge 36–38 og Bizcords Channel Service kommer dataejerskab og opdelingen mellem HTTP-controller, behandling af købet og lokal lagring. Fra uge 46’s `UploadCoordinator.Receive` kommer princippet om kun at gennemføre den overgang, den gemte tilstand tillader. Festivalens koordinator bor sammen med reservationsreglerne i BookingService.
- **Testgrænse.** TestServer-kørslerne bruger de rigtige controllere, HTTP-kontrakter og SQLite-filer med kontrolleret tid og levering. En særskilt test starter to Kestrel-servere på lokale porte og afprøver den automatiske levering. Applikationerne er beregnet til lokal demonstration med betroede kald. En rigtig betalingsudbyder, godkendelse af tjenestekald og drift under vedvarende fejl ligger uden for casen.

Se [resultaterne](resultater.md) for sammenligningen af de to udløbsregler og deres konsekvenser for begge købere.

## Fagligt grundlag

Casen forbinder tre læringsmål. Salgsløftet omsættes til en lokal garanti om højst én billetejer. Saga, kompensation og idempotens anvendes, hvor to services skal samarbejde. Valget af udløbsregel vurderes ud fra konsekvensen for begge kunder. Uge 46’s øvelse giver et eksempel på orkestrering, lokal state og kompensation. Festivalprojektets egne kørsler er dokumenteret i [resultaterne](resultater.md).

- [Underviserens festivalcase og skabelon](obsidian://open?vault=SoftwareudviklingNotes&file=03%20-%20Systemintegration%2F03%20-%20Opgaver%2FSynopsis%2FSYS%20-%20Synopsisvejledning.md)
- [Læringsmål for Systemintegration](obsidian://open?vault=SoftwareudviklingNotes&file=03%20-%20Systemintegration%2F00%20-%20Kursusgrundlag%2F02%20-%20Krav%20og%20laeringsmaal.md)
- [Kursusbeskrivelse og ugeplan](obsidian://open?vault=SoftwareudviklingNotes&file=03%20-%20Systemintegration%2F00%20-%20Kursusgrundlag%2F06%20-%20Kursusbeskrivelse%20og%20ugeplan.md)
- [Sagaens tilstand](obsidian://open?vault=SoftwareudviklingNotes&file=03%20-%20Systemintegration%2F02%20-%20Emner%2FData%20management%20design%20patterns%2FSagas%2FState%20and%20consistency%2FSaga%20state.md)
- [Lokale transaktioner og isolation i en saga](obsidian://open?vault=SoftwareudviklingNotes&file=03%20-%20Systemintegration%2F02%20-%20Emner%2FData%20management%20design%20patterns%2FSagas%2FState%20and%20consistency%2FSaga%20consistency%20and%20isolation.md)
- [Idempotens og sikre gentagelser](obsidian://open?vault=SoftwareudviklingNotes&file=03%20-%20Systemintegration%2F02%20-%20Emner%2FMicroservice%20resiliency%2FIdempotency.md)
- [Week 36 - Channel Service boundary decisions and evidence](obsidian://open?vault=SoftwareudviklingNotes&file=03%20-%20Systemintegration%2F03%20-%20Opgaver%2FSemester%20Project%20-%20Bizcord%2F02%20-%20Weekly%20Requirements%2FWeek%2036%20-%20Channel%20Service%20boundary%20decisions%20and%20evidence.md)
- [Week 37 - Microservice setup and message client tasks](obsidian://open?vault=SoftwareudviklingNotes&file=03%20-%20Systemintegration%2F03%20-%20Opgaver%2FSemester%20Project%20-%20Bizcord%2F02%20-%20Weekly%20Requirements%2FWeek%2037%20-%20Microservice%20setup%20and%20message%20client%20tasks.md)
- [Week 38 - Domain Model Shared Model and REST API](obsidian://open?vault=SoftwareudviklingNotes&file=03%20-%20Systemintegration%2F03%20-%20Opgaver%2FSemester%20Project%20-%20Bizcord%2F02%20-%20Weekly%20Requirements%2FWeek%2038%20-%20Domain%20Model%20Shared%20Model%20and%20REST%20API.md)
- [Uge 46 · Implementeret saga og evidens](obsidian://open?vault=SoftwareudviklingNotes&file=03%20-%20Systemintegration%2F03%20-%20Opgaver%2FSemester%20Project%20-%20Bizcord%2F02%20-%20Weekly%20Requirements%2FWeek%2046%20-%20Task%2002%20-%20Implement%20the%20Saga%20pattern%20in%20.NET%20using%20Rebus%20-%20l%C3%B8sning%20og%20evidens.md)
- Sam Newman, *Building Microservices*, kapitel 6 om sagaer og kapitel 12 om idempotens.
