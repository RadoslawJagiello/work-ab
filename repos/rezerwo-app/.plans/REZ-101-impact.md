# REZ-101: Mapa wpływu zmiany początku tygodnia

Status: analiza z 2026-12-15, bez zmian w kodzie.
Źródła: `.plans/REZ-101.md`, `.plans/REZ-101-changes.md`, `.plans/REZ-101-with-lsp.md`, kod w `rezerwo-app`, `../rezerwo-e2e`, `../rezerwo-reports`.

## Zmiana, której dotyczy mapa

- **Dziś (w kodzie):** tydzień trwa od poniedziałku 00:00 do następnego poniedziałku 00:00 czasu lokalnego biura. Tak liczą `OccupancyWindow` (API), `occupancyCaption` (web), `ledgerBucket` (e2e) i `raport_tygodniowy.py` (reports). Tak też definiuje tydzień `rezerwo-reports/definicje.md`.
- **Plan REZ-101:** tydzień finansowy, czyli od poniedziałku 06:00 do następnego poniedziałku 06:00 czasu lokalnego biura (OpenWiki `openwiki/week-policy.md#finance-week`). Plan stosuje go tylko do nowego pola `weekly_booking_count` w `GET /rooms`.

Dzień rozpoczęcia tygodnia się nie zmienia, nadal jest to poniedziałek. Przesuwa się tylko godzina, o 6 h. Z tego wynikają dwa rodzaje skutków:

1. **Wybór bieżącego tygodnia.** Od poniedziałku 00:00 do 05:59 czasu lokalnego tydzień finansowy jest jeszcze poprzednim tygodniem, a tydzień kalendarzowy już nowym. W tym oknie licznik API i raport pokazują inne tygodnie, więc zwykle inne liczby.
2. **Przypisanie rezerwacji.** Rezerwacja, która zaczyna się w poniedziałek między 00:00 a 05:59 czasu lokalnego, trafia do innego tygodnia. Złota reguła 3 i `BookingService` (`outside_office_hours`, godziny `opens_at`/`closes_at` w strefie biura) nie pozwalają utworzyć jej przez API, dopóki biuro otwiera się o 06:00 lub później (seed: 08:00). Ten skutek dotyczy więc tylko danych wstawionych z pominięciem API (testy, migracje, import) albo biur z `opens_at` przed 06:00.

Legenda: **U** to ustalenie, czyli fakt odczytany z kodu. **P** to przypuszczenie, czyli wniosek, którego nie potwierdziłem uruchomieniem, albo skutek zależny od decyzji spoza planu.
Testów nie uruchamiałem. Lokalnie nie ma `dotnet` ani `pytest`, a systemowy Python 3.9 nie importuje `raport_tygodniowy.py`, bo plik używa składni `str | None`.

## rezerwo-app

| Plik | Symbol | Skutek zmiany | Rodzaj |
|---|---|---|---|
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs` | `RoomsController.List`, `RoomRow` | To jedyne miejsce zmiany według planu. Dziś `List` nie zależy od czasu: nie ma `TimeProvider`, nie robi `JOIN offices` i nie ma `time_zone`. Po zmianie wynik `GET /rooms` zależy od zegara i strefy biura. W poniedziałek 00:00–05:59 czasu lokalnego zwraca liczniki poprzedniego tygodnia. | U |
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs` | `RoomsController.Availability` | Używa `FinanceWeek.LocalDay` i `FinanceWeek.FollowingMidnightUtc`, ale liczy dobę, a nie tydzień. Plan nie zmienia tej trasy, więc zmiana tygodnia jej nie dotyczy. | U |
| `api/lib/Rezerwo.Finance.Weeks.dll` | `FinanceWeek.Bounds`, `FinanceWeek.LocalDay` | Według `.plans/REZ-101-with-lsp.md` (dekompilacja przez LSP) `Bounds` zwraca lokalny poniedziałek 06:00 i +7 dni z `Kind = Unspecified` i nie przelicza strefy. Wywołujący sam musi cofnąć się o tydzień przed 06:00 i przeliczyć wynik na UTC. Sam w tej sesji widziałem tylko nazwy w metadanych DLL (`Bounds`, `LocalDay`, `FollowingMidnightUtc`, `start`, `endExclusive`). Ciał metod nie sprawdzałem. | P (opiera się na wcześniejszej weryfikacji) |
| `api/src/Rezerwo.Api/Rooms/RoomModels.cs` | `Room` | Dochodzi pole `weekly_booking_count`. `Room` zwraca tylko `List` (według `REZ-101-with-lsp.md`, zgodne z moim `grep`). | U |
| `api/src/Rezerwo.Api/Rooms/OccupancyWindow.cs` | `OccupancyWindow.ForOffice` | Liczy tydzień od poniedziałku 00:00 czasu lokalnego. Plan go nie zmienia, więc w API będą istnieć dwie różne definicje tygodnia. Kod produkcyjny nie używa tej klasy, używa jej tylko test. | U |
| `api/tests/Rezerwo.Api.Tests/OccupancyWindowTests.cs` | `Office_local_midnight_rotates_the_bucket` | Asercja wymaga, żeby tydzień zaczynał się o `2026-12-13T23:00:00Z` (północ w Warszawie). Według planu test pozostaje zielony. Gdyby ktoś ujednolicił `OccupancyWindow` z tygodniem finansowym, test przestanie przechodzić. Zmiana asercji byłaby wtedy zmianą reguły, a nie ukrywaniem regresji. | U (stan), P (skutek ujednolicenia) |
| `api/src/Rezerwo.Api/Maintenance/OccupancyCacheKey.cs` | `OccupancyCacheKey.ForOffice` | Wyrównuje klucz do poniedziałku względem epoki `2025-01-06` (poniedziałek). Przyjmuje `DateOnly`, więc nie może wyrazić granicy 06:00. Jeśli cache zajętości ma działać według tygodnia finansowego, klucz w poniedziałek 00:00–05:59 wskaże zły tydzień. Klasa nie ma dziś odwołań. | U (kod), P (skutek) |
| `api/src/Rezerwo.Api/Billing/BookingExportKey.cs` | `BookingExportKey.Build` | Klucz `{office}/{ISO-rok}/P{ISO-tydzień}` liczony z lokalnej daty (`ISOWeek`). Tydzień ISO zaczyna się w poniedziałek 00:00. Rezerwacja z poniedziałku 00:00–05:59 dostanie tu inny numer tygodnia niż w tygodniu finansowym. Klasa nie ma dziś odwołań, a eksporty są poza zakresem REZ-101. | U (kod), P (skutek) |
| `api/src/Rezerwo.Api/Infrastructure/SqliteExtensions.cs` | `SeedAsync` | Seed dodaje przyszłe rezerwacje od `now` (zegar z DI) o 09/11/13/15 UTC. Godzina 06:00 lokalnie ich nie dotyczy. Jeśli zegar w teście ustawi się przed startem hosta, rezerwacje z seeda wpadną do badanego tygodnia. To nie zależy od wyboru 00:00 czy 06:00, ale zmienia liczniki w teście (`REZ-101-with-lsp.md`, pkt 2). | U |
| `api/src/Rezerwo.Api/Bookings/BookingService.cs` | walidacja `outside_office_hours` | Blokuje start przed `opens_at` w strefie biura. Dlatego zwykłe rezerwacje nigdy nie zaczynają się w poniedziałek 00:00–05:59, a przesunięcie granicy nie zmienia przypisania rezerwacji utworzonych przez API. Testy granicznych godzin muszą wstawiać dane bezpośrednio do SQLite. | U |
| `api/src/Rezerwo.Api/Bookings/RecurrenceSlot.cs` | `NextWeeklyOccurrence` | Dodaje 7 dni. Nie zależy od początku tygodnia. | U (bez wpływu) |
| `api/src/Rezerwo.Api/Maintenance/AuditRetention.cs` | `CanDelete` | Okno kroczące 28 dni. Nie zależy od początku tygodnia. | U (bez wpływu) |
| `api/src/Rezerwo.Api/Billing/BillingService.cs` | `FirstDay`, `InMonth` | Okresy miesięczne. Nie zależą od początku tygodnia. | U (bez wpływu) |
| `web/apps/admin/components/occupancy-caption.ts` | `occupancyCaption` | Buduje podpis „pon–niedz” od daty biura (`(getUTCDay()+6)%7`). Nie zna godziny, więc nie odda tygodnia finansowego, który kończy się w poniedziałek o 05:59. Jeśli kiedyś podpisze licznik z API, w poniedziałek 00:00–05:59 pokaże nowy tydzień, a licznik będzie dotyczył poprzedniego. Funkcja nie ma dziś odwołań. UI jest poza zakresem REZ-101. | U (kod), P (skutek) |
| `web/packages/date-utils/src/index.ts` | `toOfficeDate`, `todayIso` | Zwracają tylko datę (bez godziny). Każde przyszłe wyznaczanie tygodnia w UI na ich podstawie zacznie tydzień o 00:00. | P |
| `web/packages/api-client/src/index.ts`, `index.test.ts` | `ApiRoom`, `mapRoom`, test `maps rooms…` | `mapRoom` kopiuje wybrane pola, więc nowe pole w JSON nie zmieni wyniku i test `toEqual` dalej przejdzie. Licznik nie trafi do UI bez osobnej zmiany typu `Room` w kliencie. | U |
| `tickets/REZ-100.md` | Story 1, „zgodność z raportem tygodniowym” | Story wymaga, żeby licznik i raport tygodniowy pokazywały tę samą liczbę dla tej samej sali i tygodnia, i odsyła do `definicje.md` (poniedziałek 00:00). Plan REZ-101 przyjmuje 06:00. To sprzeczność między wymaganiem a planem. | U |

## rezerwo-e2e

Pliki z `tests/fixtures/` i `tests/support/` nie są importowane przez żaden spec (`grep`). Dziś nie wpływają na wyniki `npm test`. Wpłyną dopiero, gdy ktoś podłączy je do testów.

| Plik | Symbol | Skutek zmiany | Rodzaj |
|---|---|---|---|
| `tests/api-rooms.spec.ts` | test `GET /rooms zwraca uzgodniony zestaw pól sali` | Sprawdza dokładny zestaw kluczy przez `toEqual([...])`. Nowe pole w `GET /rooms` zepsuje ten test niezależnie od definicji tygodnia. Test działa tylko w projekcie `api`, czyli gdy ustawiono `REZERWO_API_URL`. Plan bazowy go pomija (`REZ-101-with-lsp.md` to uzupełnia). | U |
| `tests/api-rooms.spec.ts` | jw. | Test nie sprawdza wartości licznika, więc granica 00:00 lub 06:00 nie zmieni jego wyniku. Wynik `GET /rooms` zależy jednak od zegara systemowego, więc ewentualna przyszła asercja wartości byłaby niedeterministyczna. | U (stan), P (ryzyko) |
| `tests/fixtures/occupancy-response.ts` | `occupancyAt`, `occupancyResponse.rooms[0].bookings_in_week` | Oczekuje `bookings_in_week: 1` dla chwili `2026-12-13T23:00:00Z` (poniedziałek 00:00 w Warszawie) i rezerwacji `22:59:59Z` i `23:00:00Z`. Według tygodnia finansowego ta chwila należy jeszcze do tygodnia 07.12 05:00Z – 14.12 05:00Z. Obie rezerwacje są w nim, więc wynik to 2, a nie 1. Pole nazywa się `bookings_in_week`, a nie `weekly_booking_count`. | U (arytmetyka), P (czy fixture opisuje licznik REZ-101) |
| `tests/support/booking-summary.ts` | `ledgerBucket` | Wyrównuje datę do poniedziałku. Przyjmuje datę bez godziny, więc nie wyrazi granicy 06:00. | U (kod), P (skutek po podłączeniu) |
| `tests/fixtures/admin-kpi.json` | `nextGroupAt`, `summaryGroups` | Grupy `RRRR-PNN` jak w `BookingExportKey`. `nextGroupAt` = `2027-01-04T00:00:00+01:00`, czyli poniedziałek o północy. Po przejściu na tydzień finansowy przełączenie nastąpi o `06:00+01:00`. Zegar `2027-01-01T10:00+01:00` (piątek) jest daleko od granicy, więc `selectedGroup` się nie zmienia. | U (wartości), P (skutek) |
| `tests/fixtures/dashboard-calendar.ts` | `firstDayOfWeek: 1`, `endDateInclusive: true` | Poniedziałek nadal jest pierwszym dniem, więc pole jest zgodne. Zakres wyświetlany jako pon–niedz włącznie nie pokazuje, że tydzień finansowy obejmuje też poniedziałek do 05:59. | P |
| `tests/fixtures/finance-csv.ts` | `requestedDate`, `expectedRoomRows` | Data `2026-12-10` (czwartek) należy do tygodnia od `2026-12-07` w obu definicjach. Bez wpływu na oczekiwany wiersz. | U (bez wpływu) |
| `tests/fixtures/recurring-booking.ts` | `weeklySeries` | Kolejne wystąpienia co 7 dni. Nie zależy od początku tygodnia. | U (bez wpływu) |
| `tests/admin-rooms.spec.ts`, `tests/booking.spec.ts` | scenariusze UI | Działają na danych przykładowych bez API i nie pokazują licznika. Bez wpływu. | U (bez wpływu) |

## rezerwo-reports

| Plik | Symbol | Skutek zmiany | Rodzaj |
|---|---|---|---|
| `definicje.md` | sekcje „Week”, „Bookings in a week”, „Field name in other systems” | Definicja wiąże „inne systemy”: tydzień od poniedziałku 00:00 i nazwa pola `bookings_in_week`. Plan REZ-101 łamie obie reguły: przyjmuje 06:00 i nazwę `weekly_booking_count`. Do rozstrzygnięcia, czy zmienić definicję, czy plan. | U |
| `raport_tygodniowy.py` | `_week_bounds`, `rows_for_report` | Liczy tydzień od poniedziałku 00:00 (`time.min`). Bez zmian w raporcie API i raport różnią się (a) przez cały poniedziałek 00:00–05:59 czasu lokalnego, bo pokazują inne tygodnie, (b) dla rezerwacji z poniedziałku 00:00–05:59 wstawionych z pominięciem API. Narusza to wymaganie zgodności z REZ-100. | U |
| `raport_tygodniowy.py` | `--tydzien` (`_parse_requested_day`) | Raport przyjmuje dowolny dzień tygodnia. Przy granicy 06:00 sam dzień nie wystarcza dla poniedziałku, bo jego część 00:00–05:59 należy do poprzedniego tygodnia. Interfejs CLI wymagałby nowej reguły. | P |
| `tests/test_raport.py` | `test_report_shows_new_week_at_0030_on_monday_office_time` | Wymaga nowego tygodnia o 00:30 w poniedziałek (licznik 2). Jeśli raport przejdzie na 06:00, o 00:30 nadal trwa stary tydzień i licznik wyniesie 1, więc test nie przejdzie. Przy obecnym planie (raport bez zmian) test pozostaje zielony. | U (asercja), P (wynik, nieuruchomiony) |
| `tests/test_raport.py` | `test_boundary_and_dst_week_end_are_local_boundaries` | Rezerwacje `2026-12-13T22:59:59Z` i `23:00:00Z` oraz `2026-03-29T21:59:59Z` i `22:00:00Z` (zmiana czasu) leżą po obu stronach północy. Przy granicy 06:00 obie z każdej pary trafiają do tego samego tygodnia, więc oczekiwane `1` zmieni się na `2`. Test wymagałby nowych punktów granicznych 05:59:59 / 06:00 lokalnie. | U (asercja), P (wynik) |
| `tests/test_raport.py` | `test_report_uses_starts_not_created_at`, `test_cancelled_…`, `test_json_export_uses_bookings_in_week`, `test_report_without_active_rooms_prints_headers` | Rezerwacje o 09:00 UTC (10:00 w Warszawie) lub w środku tygodnia. Wynik jest taki sam w obu definicjach. | U (bez wpływu) |
| `exports/finance_partition.py` | `partition_key`, `_EPOCH` | Okresy 7-dniowe od poniedziałku `2025-01-06`, liczone z `date`. Nazwa „finance” sugeruje tydzień finansowy, ale kod nie zna godziny 06:00. Poniedziałkowe rezerwacje z 00:00–05:59 trafią do następnej partycji. | U (kod), P (czy partycje mają odpowiadać tygodniowi finansowemu) |
| `tests/test_export_contract.py` | `test_first_batch_after_holiday_rotates_partition` | Sprawdza przełączenie partycji na granicy dat niedziela → poniedziałek. Jeśli partycja przejdzie na 06:00, test będzie wymagał wejścia z godziną. | P |
| `sql/manager_digest.sql` | `cutoff.date_from` | Poniedziałek wyliczony z `:local_today`, filtr po `booking_day_local`. Dzienna agregacja nie wyrazi granicy 06:00, a w poniedziałek 00:00–05:59 zapytanie pokaże nowy tydzień. Tabela `room_occupancy_day` nie istnieje w migracjach aplikacji. | U (kod), P (skutek) |
| `sql/room_history.sql` | `strftime('%Y-P%W', booking_day_local)` | Numer tygodnia SQLite `%W` (od poniedziałku, rok kalendarzowy, a nie ISO). Liczony z daty, więc rezerwacja z poniedziałku 00:00–05:59 dostanie inny okres niż w tygodniu finansowym. Format `P%W` różni się też od `P{ISOWeek}` w `BookingExportKey` na przełomie roku. | U (kod), P (skutek) |
| `sql/office_utilization.sql` | `date_trunc('week', …)` | Składnia PostgreSQL. Tydzień od poniedziałku 00:00, tabela `booking_fact` spoza schematu aplikacji. Ten sam skutek co wyżej. | U (kod), P (skutek i miejsce uruchamiania) |
| `exports/rolling_activity.py`, `sql/data_freshness.sql` | `last_week_activity`, `seen_last_week` | Okno kroczące 7 dni od `now`. Nie zależy od początku tygodnia. | U (bez wpływu) |

## Wnioski

Ustalenia:

1. Według planu jedyna zmiana w działaniu systemu to nowe pole w `GET /rooms` (`RoomsController.List`). Żaden inny kod nie zmienia wyniku.
2. Jedyny istniejący test, który na pewno przestanie przechodzić, to `rezerwo-e2e/tests/api-rooms.spec.ts`. Przyczyną jest nowe pole, a nie granica 06:00. Test uruchamia się tylko z `REZERWO_API_URL`.
3. Plan jest sprzeczny z `rezerwo-reports/definicje.md` (00:00 i `bookings_in_week`) oraz z wymaganiem zgodności licznika z raportem w `tickets/REZ-100.md`. Bez decyzji API i raport pokażą różne liczby w poniedziałek 00:00–05:59 czasu lokalnego.
4. W trzech repo jest co najmniej 9 miejsc z tygodniem od północy. Większość z nich (`OccupancyWindow`, `OccupancyCacheKey`, `BookingExportKey`, `occupancyCaption`, `ledgerBucket`, `finance_partition`, `manager_digest.sql`, `room_history.sql`, `office_utilization.sql`) operuje na dacie bez godziny albo na module bez odwołań. Ujednolicenie na 06:00 wymagałoby zmiany typów wejścia, nie tylko stałej.

Przypuszczenia:

1. Jeśli tydzień finansowy stanie się regułą dla całego systemu, czerwone będą `OccupancyWindowTests`, dwa testy w `test_raport.py` i ewentualnie `test_export_contract.py`. Fixture `occupancy-response.ts` oczekuje wtedy złej wartości (1 zamiast 2).
2. W normalnym ruchu (rezerwacje tylko przez API, `opens_at` ≥ 06:00) przesunięcie granicy nie zmienia przypisania rezerwacji do tygodni, a jedynie moment przełączenia „bieżącego tygodnia”. To założenie przestaje działać, gdy któreś biuro dostanie `opens_at` przed 06:00.

## Pytania do rozstrzygnięcia przed W4

- Czy `definicje.md` ma przejść na tydzień finansowy (06:00), czy REZ-101 ma liczyć od 00:00 dla zgodności z raportem (REZ-100)?
- Nazwa pola: `weekly_booking_count` (plan) czy `bookings_in_week` (`definicje.md`)?
- Uwaga poboczna, niezwiązana z tygodniem: reguła 9 w `REZ-100.md` ogranicza liczniki do managera biura i administratora, także w API. Plan udostępnia pole w `GET /rooms` każdemu, również pracownikowi (`X-User-Id: 1`).
