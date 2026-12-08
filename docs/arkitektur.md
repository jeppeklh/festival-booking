# Arkitektur for FestivalBooking

BookingService og PaymentService er to selvstændigt startbare, controllerbaserede ASP.NET Core Web API-projekter i én .NET 10-solution. Den første service ejer billetten, den anden ejer betalingen. Navnet PaymentService angiver forretningsansvaret. Selve pengetrækket og tilbagebetalingen er simuleret med posteringer til en lokal database.

## Containerdiagram

```mermaid
flowchart LR
    Customer[Køber eller scenarietest]
    subgraph FestivalBooking
        Booking[BookingService · ASP.NET Core Web API]
        Payments[PaymentService · ASP.NET Core Web API]
        Broker[RabbitMQ · tre holdbare køer]
        Bdb[(BookingDatabase · SQLite)]
        Pdb[(PaymentDatabase · SQLite)]
    end
    Customer -->|HTTP · reservér og læs status| Booking
    Customer -->|HTTP · betal| Payments
    Payments -->|AMQP · PaymentSucceeded og PaymentRefunded| Broker
    Broker -->|AMQP · PaymentSucceeded og PaymentRefunded| Booking
    Booking -->|AMQP · RefundPayment| Broker
    Broker -->|AMQP · RefundPayment| Payments
    Booking -->|lokal transaktion| Bdb
    Payments -->|lokal transaktion| Pdb
```

## Hvilke beslutninger ejer hver service?

| Beslutning | Ansvar og begrundelse | Konkret mekanisme |
| --- | --- | --- |
| Hvem har den sidste plads? | Booking ejer både fristen og tildelingen. Kun én kunde kan have en aktiv reservation eller en bekræftet billet på pladsen. | [ReservationStore](../apps/BookingService/ReservationStore.cs) udløber gamle reservationer og forsøger tildeling i samme SQLite-skrivetransaktion. Et unikt, filtreret indeks beskytter pladsen ved samtidige forsøg. |
| Hvilken frist gælder? | Den annoncerede frist er fem minutter. Booking gemmer den endelige frigivelsestid for hver reservation. | Fra og med frigivelsestiden udløber reservationen ved næste statusopslag, reservationsforsøg eller bekræftelse. Ingen køber afhænger af en periodisk oprydnings timing. |
| Hvad betyder et forsinket svar? | Booking orkestrerer. En aktiv reservation kan bekræftes. For en udløbet reservation gemmes RefundPending og en refusionskommando atomisk. | Reservations-ID knytter svaret til det oprindelige køb. [ReservationSaga](../apps/BookingService/ReservationSaga.cs) beder om refundering med betalings-ID’et og afslutter først ved PaymentRefunded med begge matchende ID’er. |
| Er pengene tilbagebetalt? | PaymentService ejer både det oprindelige træk og kompensationen. Derfor måles den økonomiske effekt her. | [PaymentLedger](../apps/PaymentService/PaymentLedger.cs) registrerer ét træk pr. reservation, simuleret til 500 kr., og højst én fuld refundering pr. betalings-ID. Den unikke refusionspost er selve tilbagebetalingen i modellen. |

## Levering og genoptagelse

Kundens `POST /payments` er synkront. PaymentService svarer, så snart det simulerede træk er gemt. Kunden kan derefter læse billetstatus hos BookingService. Samarbejdet mellem de to services foregår gennem tre [beskedkontrakter](../shared/Messaging/Contracts.cs).

| Besked | Afsender → modtager | Hvad gemmes inden modtagerens ack? |
| --- | --- | --- |
| `PaymentSucceeded` (event) | Betaling → booking | Booking bekræfter en aktiv reservation. Ved udløb gemmer booking `RefundPending` og `RefundPayment` sammen. |
| `RefundPayment` (command) | Booking → betaling | Betaling kontrollerer begge ID’er og gemmer refusionsposten og `PaymentRefunded` i én lokal transaktion. |
| `PaymentRefunded` (event) | Betaling → booking | Booking afslutter den matchende reservation som `Refunded`. En dublet for samme afsluttede refundering kvitteres igen. |

**Transactional outbox.** Betalingsposten indeholder selv afsendelsesstatus for `PaymentSucceeded`. Hver service har desuden sin egen [refusionsoutbox](../shared/RefundOutbox.cs) i sin SQLite-database. En [publisher](../shared/Messaging/OutboxPublisher.cs) publicerer beskeden persistent til dens holdbare kø med mandatory routing. Først efter en publisher confirm markerer den posten som afsendt. Hvis processen går ned imellem de to trin, kan beskeden blive publiceret igen. Den samme outboxpost og tilbagebetaling identificeres med betalings-ID’et.

**Genlevering.** [Consumeren](../shared/Messaging/MessageConsumer.cs) kvitterer efter sin egen lokale behandling. En lukket kanal før ack giver RabbitMQ mulighed for at genlevere. Ved genlevering af `RefundPayment` bruger betaling samme ID, så refusionen får én økonomisk effekt. Ugyldig beskedtype, JSON, tomme ID’er eller en forkert sammenknytning af reservation og betaling afvises til den pågældende køs `.rejected`-kø.

**Tidsmæssig kobling.** Booking kan gå videre til næste køber, når `RefundPending` og kommandoen er gemt. PaymentService kan betale tilbage senere. Kunden kan i mellemtiden se `RefundPending`, også hvis pengene allerede er refunderet, og hændelsen stadig venter. Reservationsreglen bruger bookingservicens behandlingstid. Hændelserne indeholder reservations-ID og betalings-ID.

**Eksisterende databaser.** HTTP-feltet `confirmationDispatched` viser, at betaling har afsluttet afsendelsen af betalingsbekræftelsen. Ved opstart opretter booking en manglende outboxpost for ældre reservationer i `RefundPending`. Hvis en ældre version allerede har registreret tilbagebetalingen, kan PaymentService ved behandling af kommandoen gemme den manglende hændelse uden et nyt træk på refusionsregistret. Opgradér de to services sammen, så begge forstår de nye beskeder.

## Hvilke alternativer blev overvejet?

- **Koreografi.** Betaling kunne reagere på en hændelse om reservationsudløb. Så skulle den sammenholde udløb og betaling for at beslutte, om en refundering er nødvendig. Med orkestrering kan udløbsreglen og årsagen til kundestatus findes hos booking. En stoppet koordinator forsinker til gengæld afklaringen.
- **Synkron refundering.** Ét HTTP-kald kan bære både anmodning og svar. I den tidligere løsning ventede bookingconsumeren på dette svar, før den behandlede næste betaling. Nu kan en anden kundes betaling blive bekræftet, mens den første refusionskommando venter. Det kræver to ekstra kontrakter, vedvarende afsendelsesstatus og idempotente handlers.
- **Intern struktur.** Fra uge 36–38 og Bizcords Channel Service kommer dataejerskab og opdelingen mellem HTTP-controller, behandling af købet og lokal lagring. Fra uge 46’s `UploadCoordinator.Receive` kommer princippet om kun at gennemføre den overgang, den gemte tilstand tillader. Festivalens koordinator bor sammen med reservationsreglerne i BookingService.
- **Testgrænse.** Scenarietestene bruger en rigtig RabbitMQ-container, de to API’er i TestServer og særskilte SQLite-filer. Testen styrer ur og levering, så hver grænse kan reproduceres. To kørsler med Kestrel bruger de automatiske workers, herunder en kørsel med stoppet og genstartet BookingService. Betalingen er simuleret. Drift under vedvarende fejl og nedbrud i selve brokeren er ikke afprøvet.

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
